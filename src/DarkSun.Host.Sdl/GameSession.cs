using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core;
using DarkSun.Core.Audio;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;

namespace DarkSun.Host.Sdl;

/// <summary>
/// A saved game being played: its world, the script machine and event dispatcher over it, the host's movement services, the
/// picture of its region, and the clock. The text window comes from the host that owns the screen.
/// </summary>
internal sealed class GameSession : IRegionSwitch, IRegionHost
{
    /// <summary>The game clock's rate: the timer callback (exe 0x25D18, DS:11D6 += 1) is registered at 0x60 Hz.</summary>
    // orig: sub_443E2 turns its 0x60 (the argument after the timer registration at exe 0x233DC and 0x5685F) into 1,000,000 / 0x60 = 10416 microseconds, 96 Hz, at both
    // call sites; the callback also raises the palette-cycle flag every 8 ticks and advances the game time every 64
    public const int TicksPerSecond = 96;

    private readonly string _folder;
    private readonly GffArchive _shared;
    private readonly GffArchive _objects;
    private GffArchive _region;
    private readonly Func<GffArchive, GffArchive, GffArchive, IWorldView> _viewFactory;
    private readonly Action<string> _log;
    private uint _firstTick;

    private GameSession(string folder, GffArchive shared, GffArchive objects, GameWorld world, ScriptMachine machine, ScriptEvents events,
        IWorldView view, Func<GffArchive, GffArchive, GffArchive, IWorldView> viewFactory, Action<string> log, GffArchive region)
    {
        (_folder, _shared, _objects, _log) = (folder, shared, objects, log);
        _region = region;
        World = world;
        Machine = machine;
        Events = events;
        View = view;
        _viewFactory = viewFactory;
        _firstTick = world.Engine.Animations.Clock;
        Clicks = new RegionClicks(world, events, FindObject);
    }

    public GameWorld World { get; }

    /// <summary>The object under a screen point: the original's walk of the visible records with the sprite box and the opaque pixel test (<see cref="DarkSun.Core.World.ObjectAtPoint"/>), once the world
    /// has its bitmaps' data; the drawn scene's owner (<see cref="IWorldView.ObjectAt"/>) before that.</summary>
    // orig: sub_30752 exe 0x25B52 (ObjectAtPoint.Find), which the power geometry's creature finder, the hover and the clicks call with the view's origin
    internal int? FindObject(int viewX, int viewY, int screenX, int screenY)
    {
        if (World.BitmapSizes is IBitmapData data)
        {
            var found = new DarkSun.Core.World.ObjectAtPoint(World, data).Find(viewX, viewY, screenX, screenY);
            return found == DarkSun.Core.World.ObjectAtPoint.None ? null : found;
        }
        return View.ObjectAt(World, viewX, viewY, screenX, screenY);
    }

    /// <summary>The loaded game this session wraps (the world, the machine, the events and the update): what a host that drives the session from outside (a playthrough replay) reads.</summary>
    internal PlayedGame Played { get; private init; } = null!;

    /// <summary>The game folder.</summary>
    public string Folder => _folder;

    /// <summary>The archives the items' bitmaps are read from: SEGOBJEX.GFF, then the region's.</summary>
    public IReadOnlyList<GffArchive> ObjectArchives => [_objects, _region];
    public ScriptMachine Machine { get; }
    public ScriptEvents Events { get; }
    public RegionClicks Clicks { get; }
    public IWorldView View { get; private set; }

    /// <summary>The world's per-frame update (the active-actor update and the animation stepping).</summary>
    public WorldUpdate Update { get; private set; } = null!;

    /// <summary>The presentation of casts, bursts, flights and traps once connected (<see cref="ConnectPresentation"/>).</summary>
    public WorldPresentation? Presentation { get; private set; }

    /// <summary>The real-time schedule of the clock's ticks: the waits of casts and bubbles and the world window's loop keep to it (<see cref="TickPacer"/>).</summary>
    internal TickPacer Pacer { get; } = new();

    /// <summary>
    /// Makes the world's casts, bursts, flights of objects and traps create their effect objects and draw them on the GUI stack's page.
    /// </summary>
    /// <param name="stack">the GUI stack whose pages the frames are drawn on</param>
    /// <param name="drawScene">draws the world (and the cursor over it) onto the page</param>
    /// <param name="show">shows the page, pacing a frame</param>
    /// <param name="hold">lets that many game ticks pass; none ticks the world at the clock's rate (a real wait)</param>
    /// <param name="log">where the notes of what is not drawn go</param>
    // orig: the presentation calls of sub_7D86B (the direct cast), sub_7F83D (the burst), sub_89975 (the flight) and the trap's sub_89FC8, supplied by the host
    public WorldPresentation ConnectPresentation(GuiStack stack, Action<IndexedCanvas> drawScene, Action show, Action<int>? hold = null, Action<string>? log = null)
    {
        var host = new WorldPresentationHost(drawScene, show, hold ?? (ticks => HoldTicks(ticks, paced: true)), (actor, frame) => View.Sprite(World.Actors, actor, frame), log ?? _log);
        Presentation = new WorldPresentation(World, Update, stack, host) { SoundOut = Sound is { } sound ? sound.Effect : null };
        Presentation.Connect();
        return Presentation;
    }

    /// <summary>Lets game ticks pass: the clock advances by that many at the game's rate.</summary>
    /// <param name="ticks">how many ticks</param>
    /// <param name="paced">whether each tick waits for its real time (a visible window does; a hidden run does not)</param>
    internal void HoldTicks(int ticks, bool paced)
    {
        for (var tick = 0; tick < ticks; tick++)
        {
            if (paced)
            {
                Pacer.Await(World.Engine.Animations.Clock);
            }
            Update.Tick();
        }
    }

    private LoggedScriptWorld _script = null!;

    /// <summary>The session's sound once connected (<see cref="ConnectSound"/>).</summary>
    internal SdlSound? Sound { get; private set; }

    /// <summary>
    /// Gives the session its sound: one <see cref="DarkSun.Core.Audio.SoundEngine"/> over the world's music driver, the sound tables read from the game folder's DSUN.EXE, and the
    /// script's Sound and Music opcodes, the animation pass's sounds and the power presentation's sounds routed to it. The combat host's sound is routed by
    /// <see cref="SdlSound.RouteCombat"/> once the window has set its host (the window calls it when it attaches).
    /// </summary>
    /// <param name="outputs">where the sound plays (<see cref="SdlSoundOutputs.Open"/> for a real window, <see cref="SdlSoundOutputs.Silent"/> for a hidden run)</param>
    /// <param name="audioThread">whether a thread advances the music</param>
    // orig: the sound calls of the opcodes PlaySound exe 0xB33B and PlayMusic exe 0xB351, sub_29C5F and sub_45F75 (SdlSound documents them)
    internal SdlSound ConnectSound(SdlSoundOutputs outputs, bool audioThread = true, Func<DarkSun.Core.Audio.ISoundDevice, DarkSun.Core.Audio.ISoundDevice>? wrap = null)
    {
        Sound?.Dispose();
        var sound = SdlSound.Create(World, _folder, outputs, _log, audioThread, wrap);
        Sound = sound;
        _script.SoundOut = sound.Effect;
        _script.MusicOut = sound.StartMusic;
        World.Regions.ArrivalMusic = sound.StartArrivalMusic;
        // the game was loaded before its sound was connected: the load's region setup started no music, so it is started now
        World.Regions.RepeatArrivalMusic();
        sound.RouteUpdate(Update);
        sound.RouteCombat();
        if (Presentation is { } presentation)
        {
            presentation.SoundOut = sound.Effect;
        }
        if (outputs.Device.Length > 0)
        {
            _log(outputs.Device);
        }
        foreach (var note in outputs.Notes)
        {
            _log(note);
        }
        return sound;
    }

    /// <summary>The story scenes once connected (<see cref="ConnectMovies"/>).</summary>
    internal SdlStoryScenesHost? Movies { get; private set; }

    /// <summary>
    /// Connects the cinematics to the GUI session: the story scenes the game plays (the opening, the arena's introduction, the finale, the full-screen pictures of Request 6) play
    /// on the session's page through the cinematic player; the world's palette colour cycles are the table the scenes stop and restore.
    /// </summary>
    /// <param name="gui">the GUI session whose window shows the scenes (a hidden window plays none)</param>
    /// <param name="sound">the sound rules the scripts' music and sound cues call (none: a silent device until the sound host connects its engine)</param>
    /// <param name="shell">the clock and events the scenes run on (none: the session's window)</param>
    // orig: sub_60FBE exe 0x568BE through GameWorld.Scenes (sub_88637 exe 0x809F7 for Request 6); the callers are the start-up sub_6AA78 (AppCommand) and region_open_scene sub_277F3 (RegionTransition.OpenScene)
    internal SdlStoryScenesHost ConnectMovies(GuiSession gui, SoundEngine? sound = null, IMovieShell? shell = null)
    {
        // the session's sound engine plays the scenes' music and sound cues when it is connected first (the player keeps the engine it is made with)
        sound ??= Sound?.Engine;
        var movies = SdlStoryScenesHost.Create(gui.Stack, gui.Dac, Cycles, shell ?? new SdlMovieShell(gui), _folder, sound, _log, enabled: gui.Visible);
        World.Scenes = new DarkSun.Core.Cinematics.StoryScenes(movies, World);
        Movies = movies;
        // the player's music ramps (sub_45E3D, movie operations 0x65 and 0x66) are the engine's fade
        if (sound is not null)
        {
            // the session's own sound notes a fade to silence, so the next music change does not hold the screen for it (SdlSound.SceneFade)
            movies.Host.Fade = Sound is { } own && ReferenceEquals(own.Engine, sound) ? own.SceneFade : sound.FadeMusic;
        }
        return movies;
    }

    /// <summary>One main-loop iteration's world work (the active-actor update and the animation stepping).</summary>
    public Action Frame { get; set; } = () => { };

    /// <summary>The file of the region the party is in, e.g. RGN02.GFF.</summary>
    public string RegionFile => RegionFileName(World.Region);

    public static string RegionFileName(int region) => GameFiles.RegionFileName(region);

    /// <summary>Loads a saved game's first bank over the installed game's archives.</summary>
    /// <param name="viewFactory">makes the world's drawing from the region archive, GPLDATA.GFF and SEGOBJEX.GFF</param>
    public static GameSession Open(string folder, string savePath, IScriptText text, Func<GffArchive, GffArchive, GffArchive, IWorldView> viewFactory,
        Action<string> log)
    {
        var save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath)));
        var mode = SavedGameplayMode.Read(savePath);
        var session = Create(folder, save.Banks[0], save, text, viewFactory, log, newGame: false, mode);
        session.UseMode(mode);
        return session;
    }

    /// <summary>Puts the game in a mode (a new game: the player's choice; a loaded one: the mode stored beside its save) and says so in the log.</summary>
    public void UseMode(GameplayMode mode)
    {
        World.Mode = mode;
        _log(mode == GameplayMode.Fixed ? $"Gameplay: Fixed ({OriginalFixes.All.Count} of the original's bugs corrected)" : "Gameplay: Classic (the original's bugs kept)");
    }

    /// <summary>
    /// A new game: the world `_main` leaves after the title opens (every table empty, region 42, the machine's start script MAS 99 run), with no scene open.
    /// The title's Start opens the scene and makes the preset party (<see cref="StartGame"/>).
    /// </summary>
    // orig: `_main` (the DS:116A restart branch and the first boot): vm_run_gpl(MAS 99, entry 0, type 2); NewGameBank
    /// <param name="mode">the mode the new game plays in (the player's choice for new games)</param>
    public static GameSession NewGame(string folder, IScriptText text, Func<GffArchive, GffArchive, GffArchive, IWorldView> viewFactory, Action<string> log,
        GameplayMode mode = GameplayMode.Classic)
    {
        var session = Create(folder, NewGameBank.Create(), NewGameBank.WorkingSave(), text, viewFactory, log, newGame: true, mode);
        session.UseMode(mode);
        return session;
    }

    private static GameSession Create(string folder, SaveBank bank, SaveGame save, IScriptText text,
        Func<GffArchive, GffArchive, GffArchive, IWorldView> viewFactory, Action<string> log, bool newGame, GameplayMode mode)
    {
        GameSession? session = null;
        var host = new SessionRegionHost(() => session!);
        var script = new LoggedScriptWorld(log);
        var game = GameSetup.Load(folder, bank, save, text, script, host);
        var world = game.World;
        // the game's mode from the start, so the scripts the scene opening runs are already those of its mode (UseMode then says it in the log)
        world.Mode = mode;
        var region = game.RegionArchive(world.Region)!;
        session = new GameSession(folder, game.Shared, game.Objects, world, game.Machine, game.Events, viewFactory(region, game.Shared, game.Objects),
            viewFactory, log, region)
        {
            Update = game.Update,
            Played = game,
            _resource = game.Resource,
            _script = script,
        };
        // DS:0BC9 is 0 until a scene opens (a new game's title Start opens it; a loaded game's scene opens below), and region_open_scene sets it to 1; a loaded
        // game must not start at 1, or the opening below would return before it places anything
        session.Update.SceneMode = 0;
        session.Frame = session.Update.Frame;
        world.MovementHost = new RegionMovementHost(() => session.Events, () => session, log);
        // the region master script and the transition, guarded: a script that stops on something not ported is logged and the game goes on
        session.Machine.Fatal = stop => DarkSun.Core.World.ScriptBlockError.Report(world, stop);
        world.Regions.Script = (chunk, entry, type) => session.Guard("region master", () => session.Machine.Run(chunk, entry, type));
        world.Teleports.Transition = session.Enter;
        world.Flow.Links.GameOver = () => session.GameOverRequested?.Invoke();
        // the region setup (sub_6BE8E) starts the region's colour cycles on the session's table, from the region's RDAT resource of RESOURCE.GFF
        world.Regions.CycleService = session.Cycles;
        world.Regions.ColourCycleData = region => session._resource.ReadChunk(RegionData, region);
        if (newGame)
        {
            session.PrepareNewGame();
        }
        else
        {
            // orig: the native load's scene opening (region_open_scene sub_277F3 exe 0x1CBF3, the body of GameSetup.OpenSceneAfterLoad): combatants placed, the
            // first bitmap slots, the party's tile events, scene mode 1. GameSetup.OpenSceneAfterLoad itself is not called: it would replace this session's guarded
            // region script and its movement host (RegionMovementHost) with the headless ones
            session.Guard("open scene", () => world.Regions.OpenScene(false));
        }
        return session;
    }

    // the region host is the session, which exists only once the world is loaded
    private sealed class SessionRegionHost(Func<IRegionHost> session) : IRegionHost
    {
        public void SuspendScene(int region) => session().SuspendScene(region);
        public void RebuildScene(int region, bool fresh) => session().RebuildScene(region, fresh);
        public void Waiting() => session().Waiting();
        public void GuestLeaves(int selected) => session().GuestLeaves(selected);
        public void Message(string text) => session().Message(text);
    }

    /// <summary>Called when nobody in the party survives (the game-over window is the host's); the world's DS:116A is then set.</summary>
    // orig: sub_862E9 exe 0x7E459 called by sub_64340 exe 0x59D20
    public Action? GameOverRequested { get; set; }

    /// <summary>The new game's preset party (sub_6C1CC) and the game-over/title services; null for a loaded game.</summary>
    public DarkSun.Core.Frontend.NewGame? Start { get; private set; }

    // the rest of `_main`'s boot for a new game: the machine initialised by its start script, DS:11DA = 1, the party made when the scene opens
    private void PrepareNewGame()
    {
        var tables = DarkSun.Core.Frontend.CreationTables.FromExecutable(GameFiles.ReadExecutable(_folder));
        Start = new DarkSun.Core.Frontend.NewGame(World, tables);
        World.Regions.NewParty = Start.CreateParty;
        World.Screens.Dialog = true;
        Guard("MAS 99", () => Machine.Run(99, 0, ScriptMachine.Mas));
    }

    /// <summary>The title's Start: the scene of the new game opens with the preset party; the clock restarts from here.</summary>
    // orig: sub_277F3(0) exe 0x1CBF3
    public void StartGame() => Guard("start", () => World.Regions.OpenScene(false));

    /// <summary>Sets the game clock from the wall time since the session began.</summary>
    // each tick goes through the timer routine (WorldUpdate.Tick: the animation pass may run again, the game time advances); a long
    // pause (more than a second) jumps the clock first instead of ticking through it
    public void SyncClock(long elapsedMilliseconds)
    {
        var target = _firstTick + Ticks(elapsedMilliseconds);
        var animations = World.Engine.Animations;
        if (target - animations.Clock > TicksPerSecond && target > animations.Clock)
        {
            animations.Clock = target - 1;
        }
        while (animations.Clock < target)
        {
            Update.Tick();
        }
    }

    /// <summary>
    /// The numbered save the load selector chose becomes the running game, in place: bank 0 is read over the live world (<see cref="RegionBanks.RestoreGame"/>), the scene is
    /// closed before it and built again after it, and the picture follows the loaded region. The game clock, the input and screen state, the combat tables and the
    /// script machine's last run stay, as in the original.
    /// </summary>
    /// <returns>false (and the game untouched) when the file is not a saved game or its region is not in the game folder</returns>
    // orig: save_copy_from_disk exe 0x69218 restoring bank 0 into the running game, the scene closed and rebuilt around it (sub_27F55(DS:117C, 0, 1), then (0, 0)),
    // as PlaythroughSession.LoadInPlace does
    public bool LoadInPlace(string savePath)
    {
        SaveGame save;
        try
        {
            save = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(savePath)));
        }
        catch (Exception x) when (x is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log($"Load {savePath}: {x.Message}");
            return false;
        }
        if (World.Regions.Banks is not RegionBanks banks)
        {
            throw new ScriptUnsupportedException("The load needs the running game's region banks.");
        }
        if (!save.Banks.TryGetValue(0, out var bank))
        {
            _log($"Load {savePath}: the saved game has no bank 0");
            return false;
        }
        var region = SavedWorld.RegionNumber(bank);
        if (!GameFiles.Exists(_folder, RegionFileName(region)))
        {
            _log($"Load {savePath}: region {region}, but the game folder has no {RegionFileName(region)}");
            return false;
        }
        // the loaded game plays in its own mode, not the one of the game it replaces: already while its scene opens (the scripts it runs), back if the load fails
        var mode = SavedGameplayMode.Read(savePath);
        var before = World.Mode;
        World.Mode = mode;
        var done = Guard("load", () =>
        {
            World.Regions.Scene(World.Region, 0, 1, 0);
            if (!banks.RestoreGame(World, save))
            {
                throw new ScriptUnsupportedException("The saved game has no bank 0.");
            }
            World.Regions.Scene(World.Region, 0, 0, 0);
        });
        if (done)
        {
            UseMode(mode);
        }
        else
        {
            World.Mode = before;
        }
        // the clock is not saved: it goes on from where it is, so the wall time counts from here
        _firstTick = World.Engine.Animations.Clock;
        return done;
    }

    /// <summary>The clock ticks that have passed in a time.</summary>
    public static uint Ticks(long elapsedMilliseconds) => (uint)(elapsedMilliseconds * TicksPerSecond / 1000);

    private static readonly GffTag RegionData = GffTag.Parse("RDAT");

    /// <summary>The colour-cycle table the region setup starts the region's cycles on (slots 4 and 5).</summary>
    // orig: the table CS:0006 of seg_22f8
    public PaletteCycles Cycles { get; } = new();

    /// <summary>
    /// Steps the colour cycles on the palette registers (<see cref="GuiSession.StepCycles"/>); set by the host that owns the registers. Without it a due tick is dropped.
    /// </summary>
    public Action<PaletteCycles>? CycleDisplay { get; set; }

    /// <summary>
    /// Runs one frame of the world; a script that stops on something not ported is reported and the game goes on. The colour-cycle tick comes first, when the timer routine
    /// has made it due (every 8th tick).
    /// </summary>
    // orig: _main's loop at exe 0x1A935: when DS:1194 is set, sub_333FC (the colour-cycle tick) and DS:1194 = 0; then the idle pump sub_27661 and the passive
    // regeneration sub_2D3E5 (1A0A:3345)
    public void RunFrame()
    {
        PumpColourCycles();
        RunIdleFrame();
        World.Regeneration.Tick();
    }

    /// <summary>The idle pump of a main-loop pass, without the colour-cycle step before it and the passive regeneration after it in <see cref="RunFrame"/>.</summary>
    // CAPTURE: what a recorded frame event stands for. The recorder's frame (the recorder (not published) and lockstep_v2.py frame) runs the timer callback
    // exe 0x25D18 and then calls the idle pump sub_27661 exe 0x1CA61 directly. It never runs _main's loop, so sub_2D3E5 (exe 0x227E5, called only
    // from _main) does not run in a frame event; the regeneration stages (oracle/contracts/sweeps/regenerations) follow each frame event with a call of
    // it (the service cr16_regeneration, PassiveRegeneration.Tick), which is RunFrame, and replay equal. Nor does _main's colour-cycle step (DS:1194, sub_333FC):
    // the screen witness of oracle/contracts/sweeps/regions/rgn1e-walls-x1 shows the original's DAC still as loaded in the cycled entries 12-15 and
    // 225-230 after its idle frames, where a pump here had rotated them
    internal void RunIdleFrame()
    {
        Guard("frame", Frame);
        FrameShown?.Invoke();
    }

    /// <summary>What takes the cursor off the screen when the scene is rebuilt for a region change (the interface's, once a window attaches it); none: nothing.</summary>
    internal Action? RegionCursorOff { get; set; }

    /// <summary>What the scene's window does when the scene opens (its opener chooses the wait cursor); none: nothing.</summary>
    internal Action? SceneWindowOpened { get; set; }

    /// <summary>What the display does once a main-loop frame's world work is done (the frame's display exchange); none: nothing.</summary>
    internal Action? FrameShown { get; set; }

    /// <summary>The main loop's colour-cycle step: when the timer routine has made it due, the tick runs on the host's registers and the flag is cleared.</summary>
    // orig: _main exe 0x1A935 (symbolic assembly _main.asm): cmp DS:1194, 0; je skip; call sub_333FC; mov DS:1194, 0
    public void PumpColourCycles()
    {
        if (!Update.PaletteDue)
        {
            return;
        }
        CycleDisplay?.Invoke(Cycles);
        Update.PaletteDue = false;
    }

    /// <summary>Runs an action that may run scripts; script failures that mean "not ported" are logged, not thrown.</summary>
    public bool Guard(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception x) when (x is ScriptUnsupportedException or ScriptFatalException or ScriptLimitException)
        {
            _log($"{what}: script stopped: {x.Message} (last opcode {Machine.LastOpcode:X2} {ScriptOpcodes.Name(Machine.LastOpcode)})");
            return false;
        }
    }

    private GffArchive _resource = null!;

    /// <summary>The party in another region of the installed game: the region transition (the party out, the old region's bank, the new region from its bank or its file, the master script).</summary>
    // orig: sub_729F7 exe 0x69487 through PartyTport; DIVERGENCE: a region the game folder has no file for is refused before anything changes
    public bool Enter(int region, int tileX, int tileY)
    {
        if (!GameFiles.Exists(_folder, RegionFileName(region)))
        {
            _log($"Region {region}: the game folder has no {RegionFileName(region)}");
            return false;
        }
        var done = Guard($"region {region}", () => World.Regions.Enter(region, tileX, tileY));
        if (done)
        {
            _log($"Entered region {region} at tile ({tileX}, {tileY})");
        }
        return done;
    }

    void IRegionHost.SuspendScene(int region)
    {
        _suspended = true;
    }

    // the scene was closed for a region change (sub_27F55 with the suspend flag: DS:0BC9 = 4) and is not built again yet
    private bool _suspended;

    // the picture of the new region and its bitmap sizes
    // orig: sub_27F55's rebuild (exe 0x1D355, the branch with DS:0BC9 = 4, after the suspend) takes the cursor off first (sub_3988F) and nothing in the rebuild draws it again: the screen
    // witness of oracle/contracts/sweeps/regions/rgn1e-walls-x2 shows the arrival's frame without the pointer and the next frame with it. The scene opening after a load
    // or a story scene (sub_277F3, RegionTransition.OpenScene) does not: sweeps/scenes/scene01-x4 shows the pointer after the scene
    void IRegionHost.RebuildScene(int region, bool fresh)
    {
        if (_suspended)
        {
            _suspended = false;
            RegionCursorOff?.Invoke();
        }
        else
        {
            // orig: the scene opening sub_277F3 opens the scene's window WIND 3001 through the opener sub_6BCD2, which selects the wait cursor (sub_6C103(0x1177A)); the input mode 1
            // set after it (sub_28197(1)) selects the arrow only when DS:497E is not already the arrow's, so after a story scene the wait cursor stays (sweeps/scenes/scene01-x4)
            SceneWindowOpened?.Invoke();
        }
        var archive = Open(_folder, RegionFileName(region));
        _region = archive;
        View = _viewFactory(archive, _shared, _objects);
        World.BitmapSizes = new BitmapSizes(_resource, _objects, _shared, archive);
    }

    // orig: sub_729F7 calls sub_60B17 (BusyLine) with DS:14B3 after the scene's leaving phase: the line's window opener selects the wait cursor (sub_6BCD2: sub_6C103(0x1177A))
    // without the input mode's cursor word DS:497E, so the mode 1 the arrival sets (sub_28197(1)) finds that word unchanged and the wait cursor stays; the screen witness of
    // oracle/contracts/sweeps/regenerations/regen02-tport04-x2 shows it in every frame after the region change
    void IRegionHost.Waiting() => RegionWaiting?.Invoke();

    /// <summary>What shows the busy line of a region change (the interface's, once a window attaches it); none: nothing is shown.</summary>
    internal Action? RegionWaiting { get; set; }

    void IRegionHost.GuestLeaves(int selected) => _log("A guest leaves with the party: the hand-over of its things is not ported");

    void IRegionHost.Message(string text) => _log(text);

    private static GffArchive Open(string folder, string name) => GameFiles.Open(folder, name);
}
