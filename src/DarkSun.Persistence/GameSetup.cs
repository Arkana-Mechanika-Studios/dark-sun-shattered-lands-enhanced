using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.Regions;
using DarkSun.Core.World.Time;

namespace DarkSun.Persistence;

/// <summary>
/// A saved game's world wired as a host plays it: the installed game's archives, the world restored from the bank, the script
/// machine and event dispatcher over it, the per-frame update, the executable's tables, and the region transition over the save's
/// banks. Both hosts (the SDL game and the headless lockstep) start from this; each adds its own display, region host and guards.
/// </summary>
public sealed class PlayedGame
{
    internal PlayedGame(string folder, GffArchive shared, GffArchive objects, GffArchive resource, GameWorld world, ScriptMachine machine,
        ScriptEvents events, WorldUpdate update)
    {
        (Folder, Shared, Objects, Resource, World, Machine, Events, Update) = (folder, shared, objects, resource, world, machine, events, update);
    }

    public string Folder { get; }

    /// <summary>Opens the scene as the native load does (<see cref="GameSetup.OpenSceneAfterLoad"/>); a host that sets the scene mode itself does not call it.</summary>
    public void OpenScene() => GameSetup.OpenSceneAfterLoad(World, Machine, Events);

    /// <summary>GPLDATA.GFF.</summary>
    public GffArchive Shared { get; }

    /// <summary>SEGOBJEX.GFF.</summary>
    public GffArchive Objects { get; }

    /// <summary>RESOURCE.GFF.</summary>
    public GffArchive Resource { get; }

    public GameWorld World { get; }
    public ScriptMachine Machine { get; }
    public ScriptEvents Events { get; }

    /// <summary>The world's per-frame update (the timer callback and the idle pump).</summary>
    public WorldUpdate Update { get; }

    /// <summary>The file of a region, e.g. RGN02.GFF.</summary>
    public static string RegionFileName(int region) => GameFiles.RegionFileName(region);

    /// <summary>A region's archive, or null when the game folder has none.</summary>
    public GffArchive? RegionArchive(int region) => GameFiles.TryOpenRegion(Folder, region);

    /// <summary>The bitmap sizes of a region's scene (what the world reads back of its display).</summary>
    public BitmapSizes SizesFor(GffArchive region) => new(Resource, Objects, Shared, region);
}

/// <summary>Builds a <see cref="PlayedGame"/>.</summary>
public static class GameSetup
{
    /// <summary>The instruction limit of a host's script runs: the original has none; a script that loops without asking anything fails instead.</summary>
    public const long InstructionLimit = 10_000_000;

    /// <summary>
    /// Restores a bank over the installed game in <paramref name="folder"/>. The region transition is wired over <paramref name="save"/>'s banks
    /// with <paramref name="regionHost"/>; the region master script runs on the machine (a host that guards script failures replaces
    /// <see cref="RegionTransition.Script"/>), and PartyTport / Teleport call the transition (<see cref="ActorTeleport.Transition"/>, a host may wrap it).
    /// </summary>
    /// <param name="services">the script services the world does not model (logged)</param>
    public static PlayedGame Load(string folder, SaveBank bank, SaveGame save, IScriptText text, IScriptWorld services, IRegionHost regionHost)
    {
        var shared = Open(folder, "GPLDATA.GFF");
        var objects = Open(folder, "SEGOBJEX.GFF");
        var number = SavedWorld.RegionNumber(bank);
        var regionFile = PlayedGame.RegionFileName(number);
        if (!GameFiles.Exists(folder, regionFile))
        {
            throw new FileNotFoundException($"The save is in region {number}, but the game folder has no {regionFile}.");
        }
        var region = Open(folder, regionFile);
        var names = new WorldRegisters();
        var resource = Open(folder, "RESOURCE.GFF");
        GameWorld? game = null;
        GffArchive? RegionArchive(int n) => GameFiles.TryOpenRegion(folder, n);
        // the creatures and objects of the party's region live in its own file; the resource source follows the world's region
        var resources = new RegionResources(new GameResources(objects, resource), () => game?.Region ?? number, RegionArchive);
        var world = SavedWorld.Restore(bank, shared, region, names, services, resources);
        game = world;
        // the Fixed mode's corrections of the game's own scripts (ScriptFixes); the world's mode is read at each load, as GameSession sets it after this
        var machine = new ScriptMachine(new FixedScriptLibrary(new ScriptLibrary(shared), () => world.Mode, Console.Error.WriteLine),
            new ScriptHost(names, world.Objects, text, world, world.Random.Next), SavedScriptVariables.Read(bank))
        {
            InstructionLimit = InstructionLimit,
        };
        // the original runs its boot script (MAS 99) before any game is loaded; it stores to a local, which sets VM_STORAGE_DIRTY for good (never reset),
        // so the first script run after a load clears the locals the save restored. orig: VM_STORAGE_DIRTY 377C:0000, vm_clear_storage exe 0xD0BE
        machine.Memory.LocalsChanged = true;
        var events = new ScriptEvents(machine, world);
        world.BitmapSizes = new BitmapSizes(resource, objects, shared, region);
        // a line of sight that leaves the grid reads the UI font the heap placed after the map (MapNeighbourhood.FontAfterMap)
        if (resource.ReadChunk(Font.FontType, Font.UiFontId) is { } font)
        {
            world.MapNeighbourhood = MapNeighbourhood.FontAfterMap(font);
        }
        // the items' icons come from their object definitions (sub_7B837)
        world.Containers.Resources = resources;
        if (resource.ReadChunk(GffTag.Parse("VECT"), 1) is { } vect)
        {
            world.Areas.AngleTable = AreaCollectors.ReadAngleTable(vect);
        }
        // the combat AI's fixed tables are part of the player's executable: read at run time, never stored; without it the guards of the tables
        // (a table that is not loaded) would end scripts and fights late and far from the cause, so a missing executable fails here
        var executable = GameFiles.TryReadExecutable(folder)
            ?? throw new FileNotFoundException($"The game folder has no DSUN.EXE; the game's tables are read from it.", Path.Combine(folder, GameFiles.ExecutableName));
        // the AI tables, the power descriptors with the school masks and the gate tables
        world.LoadExecutableTables(executable);
        // the doors, gates and beds an actor's use changes need the item template of the actor and the animation selector table; the display devices are the host's
        world.Engine.Host = new WorldRequestHost(world);
        // the timed events of kind 3 (an actor's fade) and 5 (a queued-effect visual) a saved game holds, and the visuals the effect pool releases
        // orig: sub_32B8C exe 0x27F8C, sub_7E49E exe 0x75D4E, sub_7E7CD exe 0x7607D
        world.Time.Host = new QueuedEffectTimeHost(world.QueuedVisuals, NullTimeHost.Instance, new ActorFadeEvent(world, world.QueuedVisuals));
        // the item scripts, use-with and power learning of the inventory, and the door-list script an actor's use runs
        // orig: sub_1427A, sub_13D0F, sub_13C77 (ItemScripts); the door-list call 039D:0319 (ScriptEvents.DoorAction)
        world.ItemUse.Services = new ItemScripts(world, events, world.Spells);
        world.ActorUse.Door = events.DoorAction;
        var update = new WorldUpdate(world, events);
        // the move-onto-tile event reaches the region's move triggers (a host with a screen replaces the movement host) and so does an actor's creation
        ConnectEvents(world, events);
        // the region transition: the banks over the save, the region files, the script machine for the master script, PartyTport and Teleport calling it
        var regions = world.Regions;
        world.RemovalServices = new RegionRemovalServices(world);
        regions.Banks = new RegionBanks(save, shared, RegionArchive, resources, machine.Memory.Variables);
        // the transfer chunks a saved game carries come back with it (the working archive of the original holds them)
        foreach (var chunk in save.Others)
        {
            regions.Archive.Restore(chunk.Type.Value, chunk.Id, chunk.Bytes);
        }
        regions.Source = RegionFiles.In(folder);
        regions.Host = regionHost;
        machine.Fatal = stop => ScriptBlockError.Report(world, stop);
        regions.Script = (chunk, entry, type) => machine.Run(chunk, entry, type);
        world.Teleports.Transition = regions.Enter;
        world.Teleports.Transfer = regions.Transfer.Send;
        return new PlayedGame(folder, shared, objects, resource, world, machine, events, update);
    }

    /// <summary>
    /// The scene opening the native load runs before the world's first idle boundary: the combatants placed on the map (footprints cleared and set, each centred on its tile,
    /// the first draw's bitmap cache slots) and the tile event of every party member in order, whose last member leaves the event registers (names 0x21, 0x22,
    /// 0x26 to 0x28) a script then reads. The tile events and creations reach the region's scripts (<see cref="ConnectEvents"/>).
    /// </summary>
    // orig: region_open_scene sub_277F3 exe 0x1CBF3 = RegionTransition.OpenScene (sub_2F243 the region's walls, sub_6C3A2 and ActorPlacer sub_6C65F exe 0x62B0F, sub_315E0, the
    // centred redraw sub_293EF, then sub_13BA1 exe 0x8FA1 for the party handles 0..3); the evidence is the native scene boundary of the three-save probe and of the
    // frozen-load packet; tests: EventLockstepSweepProbeTests
    // DIVERGENCE: the display half of the opening (windows, cursors, palette) is not reproduced (IRegionHost is the host's). The scene mode becomes 1 (running)
    public static void OpenSceneAfterLoad(GameWorld world, ScriptMachine machine, ScriptEvents events)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(machine);
        ConnectEvents(world, events);
        world.Regions.Script = (chunk, entry, type) => machine.Run(chunk, entry, type);
        world.Regions.OpenScene(false);
    }

    /// <summary>
    /// Connects the world's tile announcements to the region's move-tile event: an actor that moves onto a tile and a combatant that is created
    /// (the arrival of actor_create) both run it, so the creation writes the event registers (names 0x21, 0x22, 0x26 to 0x28) as the original's does.
    /// </summary>
    // orig: sub_13BA1 exe 0x8FA1 called by the movement pass sub_2ABAF and by actor_create sub_2E48A exe 0x2388A (flag 6) and the scene opening sub_277F3
    //. The SDL host's own movement host replaces the one set here
    public static void ConnectEvents(GameWorld world, ScriptEvents events)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(events);
        world.MovementHost = new ScriptMovementHost(events);
        if (world.Creation is { } creation)
        {
            creation.Arrival = new ScriptArrivalEvents(events, new AwarenessArrivalEvents(world, NoArrivalEvents.Instance));
        }
    }

    internal static GffArchive Open(string folder, string name) => GameFiles.Open(folder, name);
}
