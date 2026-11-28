using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Regions;

/// <summary>
/// The party's move into another region and the region master script:
/// suspend the scene, save the outgoing party and region bank, remove the region's own objects, change the region, restore its bank or build it fresh
/// from the region file, rebuild the scene, run the region's master script.
/// </summary>
// orig: sub_729F7 exe 0x69487 (region, tileX, tileY), reached from PartyTport sub_73F97 exe 0x6AC07; the scene phase sub_27F55 exe 0x1D355, the region setup
// sub_6BE8E exe 0x6233E and sub_6C3A2 exe 0x62852; tests: TravelRtransTests, TravelRtransReplayTests
public sealed class RegionTransition(GameWorld world)
{
    private const int MasterScript = 2;

    /// <summary>The region whose opening plays the arena's introduction (the region a new game starts in).</summary>
    // orig: the compare of DS:117C with 0x2A at the start of sub_277F3 exe 0x1CBF3
    private const int ArenaRegion = 42;
    private const int MaxRegion = 0x63;
    private const byte NoneMark = 0xFF;
    private const int MarkedExternalId = -1101;
    private const int ClassMask = 7;
    private const int PortalClass = 6;
    private const int CreateFlags = 6;
    private const int PartyTemplateBase = 300;
    private const int CombatTemplateField = 24;
    private const int ItemStride = 21;

    private PartyTransfer? _transfer;

    /// <summary>The world that changes region.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>The saved region banks.</summary>
    public IRegionBanks Banks { get; set; } = NullRegionBanks.Instance;

    /// <summary>The region files.</summary>
    public IRegionSource Source { get; set; } = NoRegionSource.Instance;

    /// <summary>The colour-cycle block of the region now set up (the region's RDAT resource).</summary>
    // orig: the block DS:653A93, filled by sub_6C5C1
    public RegionColourCycles ColourCycles { get; } = new();

    /// <summary>The region's RDAT resource, or null when it has none; without this function no region has colour cycles.</summary>
    // orig: vm_resource_read('RDAT', region) inside sub_6C5C1 (replaced.csv: the resource lookup over the open archives is the host's)
    public Func<int, byte[]?>? ColourCycleData { get; set; }

    /// <summary>
    /// The host's part of the arrival music: stops what the driver reports finished (sub_455B4 / sub_455F9) and starts the music slot with the transition of 5000 milliseconds
    /// (sub_45F75). Without one (a game with no sound) the world only reports the slot to the completeness observer.
    /// </summary>
    // orig: sub_6BE8E exe 0x6233E, its first step: with DS:1162 == 1, "if (sub_455B4()) sub_455F9(); sub_45F75(0x1388, byte 3931:028C);" (sub_455B4 / sub_455F9 are replaced.csv host
    // queries; sub_45F75 = SoundEngine.PlayMusic)
    public Action<int>? ArrivalMusic { get; set; }

    /// <summary>The colour-cycle service the region setup starts the region's two cycles on.</summary>
    public IColourCycleService CycleService { get; set; } = NullColourCycleService.Instance;

    /// <summary>The display of the scene.</summary>
    public IRegionHost Host { get; set; } = NullRegionHost.Instance;

    /// <summary>The party of a new game, made when the region is set up with nothing on the map.</summary>
    // orig: sub_6C1CC exe 0x6267C (ftitle: NewGame.CreateParty); default: nothing
    public Action? NewParty { get; set; }

    /// <summary>The chunks the party and single actors leave in the working archive while they cross.</summary>
    public TransferArchive Archive { get; } = new();

    /// <summary>
    /// Runs a script of the script machine (chunk, entry, type), which is up. Without it the machine's gate is not 2 and the master script does nothing.
    /// </summary>
    // orig: vm_run_gpl exe 0x97D1 (the gate 377C:000B == 2 is the machine's)
    public Action<int, int, int>? Script { get; set; }

    /// <summary>Called at the stages a case observes: "serialized", "restored", "master" (entering the master script) and "mastered".</summary>
    public Action<string>? Probe { get; set; }

    /// <summary>The party transfer (the outgoing and incoming party, single actors).</summary>
    public PartyTransfer Transfer => _transfer ??= new PartyTransfer(World, Archive);

    /// <summary>Moves the party into a region at a tile; whether the transition finished.</summary>
    // orig: sub_729F7 exe 0x69487
    public bool Enter(int region, int tileX, int tileY)
    {
        (region, tileX, tileY) = ((short)region, (short)tileX, (short)tileY);
        var world = World;
        var rebuilt = true;
        var fresh = false;
        if (world.Engine.Host.CursorOverrideActive())
        {
            // orig: sub_7BEE0 (a guest is present), then 4281:006B = sub_7C5F0(the selected member)
            Host.GuestLeaves(world.Registers.SelectedActor);
        }
        RemoveMarked();
        Scene(region, 0, 1, 0);
        world.EndDialogs();
        Host.Waiting();
        ForgetAnimations();
        if (!Transfer.Outgoing(region, tileX, tileY))
        {
            return Failed("The party could not be written into the working archive.");
        }
        if (!Banks.Serialize(world, world.Region))
        {
            return Failed("The region could not be saved into the working archive.");
        }
        Probe?.Invoke("serialized");
        var visible = world.Resolver.Visible;
        while ((visible.Records[VisibleObjects.RecordSize * 0 + 5] & VisibleObjects.InUse) != 0)
        {
            world.Removal.Remove(0, 1, 0);
        }
        world.Region = (short)region;
        if (Banks.Restore(world, region))
        {
            for (var index = 0; index < VisibleObjects.Capacity && (visible.Get(index).Flags & VisibleObjects.InUse) != 0; index++)
            {
                var owner = visible.Owner(index);
                if (owner >= 0 && owner < ActorTable.Capacity)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(world.Actors.RecordBytes(owner)[ActorRecordLayout.BitmapIndex..], -1);
                }
            }
        }
        else
        {
            fresh = true;
        }
        Probe?.Invoke("restored");
        var count = 0;
        while (count < VisibleObjects.Capacity && (visible.Get(count).Flags & VisibleObjects.InUse) != 0)
        {
            count++;
        }
        visible.Count = count;
        rebuilt = Scene(region, fresh ? 1 : 0, 0, 1);
        // orig: sub_293EF(selected, 0), then sub_292E1 (the redraw, which builds the actors of the static objects in the window)
        world.Engine.View.CenterOn(world.Registers.SelectedActor, 1);
        Probe?.Invoke("master");
        RunMaster(region);
        Probe?.Invoke("mastered");
        if (!rebuilt)
        {
            Host.Message($"No party member could be placed in region {region}.");
        }
        return true;
    }

    private bool Failed(string text)
    {
        Host.Message(text);
        throw new ScriptFatalException(text);
    }

    // orig: sub_73312 exe 0x69DA2: every object with the external id -1101 whose class is below 6 is removed (mode 1)
    private void RemoveMarked()
    {
        var world = World;
        var cursor = 0;
        while (true)
        {
            var actor = world.Objects.Next(ref cursor, MarkedExternalId);
            if (actor == ObjectStore.NoObject)
            {
                break;
            }
            if ((world.Actors.Flags(actor) & ClassMask) >= PortalClass)
            {
                continue;
            }
            world.Removal.Remove(world.Actors.VisibleIndex(actor), 1, 0);
        }
    }

    // orig: sub_729F7 exe 0x69487: for the actors from 5, the timed events go and a live animation slot becomes the deferred resource
    private void ForgetAnimations()
    {
        var world = World;
        var visible = world.Resolver.Visible;
        for (var actor = PartyRoster.FirstOtherHandle; actor < ActorTable.Capacity; actor++)
        {
            world.RemovalServices.CancelTimedEvents(actor);
            var animation = world.Actors.Animation(actor);
            if (animation >= 0 && world.Engine.Animations.Cache is { } cache)
            {
                world.Actors.SetAnimation(actor, (short)-cache.Resource(animation));
                var at = world.Actors.VisibleIndex(actor);
                var record = visible.Get(at);
                visible.Set(at, record with { Flags = (byte)(record.Flags & ~0x40) });
            }
        }
    }

    /// <summary>
    /// The scene phase: a suspend (low word of the options not 0) closes the scene for a region change; a rebuild builds it again for the region
    /// (the high word asks for the incoming party). Returns false when the rebuild placed no party member.
    /// </summary>
    // orig: region_scene_phase sub_27F55 exe 0x1D355 (region, fresh, options): with no scene (DS:0BC9 == 0) only the region word changes
    public bool Scene(int region, int fresh, int options, int incoming)
    {
        var world = World;
        var result = true;
        if (world.SceneMode == SceneModes.None)
        {
            world.Region = (short)region;
            return true;
        }
        if (options != 0)
        {
            world.SceneMode = SceneModes.RegionChange;
            world.WorldEnabled = false;
            world.Engine.Animations.Release(world.Resolver.Visible);
            Host.SuspendScene(region);
            return true;
        }
        if (world.SceneMode != SceneModes.RegionChange)
        {
            return true;
        }
        world.Engine.View.ScrollStep = 8;
        world.Region = (short)region;
        Setup(region, fresh != 0, fresh != 0);
        if (incoming != 0)
        {
            result = Transfer.Incoming(region);
        }
        world.Engine.Animations.Rebuild();
        CreateActors();
        ForgetBitmaps();
        LoadWalls(region);
        LoadVisibleBitmaps();
        Host.RebuildScene(region, fresh != 0);
        world.WorldEnabled = true;
        world.SceneMode = SceneModes.Running;
        world.Engine.View.Pending = 1;
        world.Engine.Input.Set(1);
        return result;
    }

    // orig: sub_6C5C1(region) exe 0x62A71, which the original runs just before sub_6BE8E; the block also holds the cells 3931:0263..028C (the combat music table, the region music),
    // of which the driver keeps the region music
    private void ReadRegionData(int region)
    {
        if (ColourCycleData is null)
        {
            return;
        }
        ColourCycles.Read(ColourCycleData(region));
        World.Engine.Music.Driver.RegionMusic = ColourCycles.MusicSlot;
        // the combat music table lies in the same block: 3931:0263 is block byte 6 (ids 0x263, tracks 0x277, default 0x28B)
        Array.Copy(ColourCycles.Block, CombatMusicTable.BlockOffset, World.Engine.Music.CombatTable.Cells, 0, RegionColourCycles.BlockSize - CombatMusicTable.BlockOffset);
    }

    /// <summary>
    /// Starts the arrival music of the scene already set up: for a host that connects its sound after the game was loaded (the load's region setup then had no sound to start the music
    /// on). Nothing while no scene is running.
    /// </summary>
    // DIVERGENCE: the original has its sound from the start, so the setup of a load starts the music itself; this repeats that step once the host has a sound
    public void RepeatArrivalMusic()
    {
        if (World.SceneMode != SceneModes.None)
        {
            StartArrivalMusic();
        }
    }

    // orig: sub_6BE8E exe 0x6233E, first step: when sound is on (DS:1162 == 1), sub_455B4 / sub_455F9 (the host's) and sub_45F75(0x1388, byte 3931:028C)
    // C: the original starts the music on every setup, the load path (sub_277F3) and the region change alike, before the map is read; a game with no RDAT source has no block to read
    private void StartArrivalMusic()
    {
        if (ColourCycleData is null || !World.Engine.Music.Enabled)
        {
            return;
        }
        var slot = World.Engine.Music.Driver.RegionMusic;
        if (ArrivalMusic is { } start)
        {
            start(slot);
        }
        else if (Exercise.Observer is { } observe)
        {
            observe("music", slot.ToString());
        }
    }

    // orig: sub_6BE8E exe 0x6233E: after the map, slot 4 is started from the block's bytes 0..2 (first, count, speed / 10) when its count (byte 1) is above 0, else stopped; slot 5 the same from 3..5.
    // The block is the region's RDAT, which the original reads with sub_6C5C1(region) just before the setup (sub_277F3, the scene opening, calls it right before sub_6BE8E; the
    // region change does so in its suspend phase, which this load path does not have): here it is read from the region being set up, the same region and the same bytes
    // The block is read first (ReadRegionData): the music step that opens sub_6BE8E uses its byte 0x2F
    private void StartColourCycles(int region)
    {
        if (ColourCycleData is null)
        {
            return;
        }
        for (var index = 0; index < 2; index++)
        {
            var cycle = ColourCycles.Cycle(index);
            if (cycle.Count > 0)
            {
                CycleService.Start(4 + index, cycle.Start, cycle.Count, (ushort)(cycle.Speed / 10));
            }
            else
            {
                CycleService.Stop(4 + index);
            }
        }
    }

    // orig: sub_6BE8E exe 0x6233E (region, fresh, newParty, clearMarks): the arrival music, the map (sub_31ADB reads GMAP and clears the marks when asked), and for a fresh region
    // the placements, with the party kept through the read
    private void Setup(int region, bool fresh, bool clearMarks)
    {
        var world = World;
        ReadRegionData(region);
        StartArrivalMusic();
        var visible = world.Resolver.Visible;
        if (clearMarks && world.Map is not null && Source.Grid(region) is { } grid)
        {
            // orig: sub_31ADB exe 0x26EDB reads GMAP into the live map and clears bit 20 of the cells (row < 98, column < 98)
            world.Map = grid;
        }
        if (clearMarks && world.Map is not null)
        {
            for (var row = 0; row < 0x62; row++)
            {
                for (var column = 0; column < 0x62; column++)
                {
                    RegionGrid.ClearFlag(world.Map, column, row, RegionGrid.Occupied);
                }
            }
        }
        StartColourCycles(region);
        if (!fresh)
        {
            return;
        }
        var kept = new VisibleRecord[PartyRoster.Size];
        if (visible.Count != 0)
        {
            for (var member = 0; member < PartyRoster.Size; member++)
            {
                var index = world.Actors.VisibleIndex(member);
                if (index > -1)
                {
                    kept[member] = visible.Get(index);
                }
            }
        }
        var had = visible.Count != 0;
        ReadPlacements(region);
        if (!had)
        {
            // orig: sub_6BE8E's last step, sub_6C1CC, when the visible count DS:1F72 was 0 (a new game)
            NewParty?.Invoke();
            return;
        }
        var selected = world.Registers.SelectedActor;
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var record = kept[member];
            if ((record.Flags & VisibleObjects.InUse) == 0)
            {
                continue;
            }
            int x = record.X, y = record.Y;
            if (selected == member || world.PlaceFollowers)
            {
                new CombatStart(world).FreeSpotNear(ref x, ref y);
            }
            var template = BinaryPrimitives.ReadInt16LittleEndian(combat.AsSpan(member * stride + CombatTemplateField)) + PartyTemplateBase;
            if (world.Creation is not { } creation || creation.Create(template, member, x, y, record.Z, ClassMask, 0) == -1)
            {
                continue;
            }
            var shown = visible.Get(world.Actors.VisibleIndex(member));
            visible.Set(world.Actors.VisibleIndex(member), shown with { Flags = (byte)(shown.Flags | ClassMask) });
            var flags = world.Actors.Flags(member);
            world.Actors.SetFlags(member, selected == member || world.PlaceFollowers ? (byte)(flags & 0x7F) : (byte)(flags | 0x80));
        }
    }

    // orig: sub_2F86C exe 0x24C6C: nothing while animation commands are off or for a region outside 1..99
    private void ReadPlacements(int region)
    {
        if (!World.Engine.Animations.CommandsEnabled || region is <= 0 or > MaxRegion)
        {
            return;
        }
        if (Source.Placements(region) is { } placements)
        {
            World.Resolver.Visible.ReadPlacements(placements);
        }
    }

    // orig: sub_6C3A2 exe 0x62852: each placement whose owner is still a negated template (a creature or item of class 6 or 7, or any door or gate)
    // becomes an actor; doors and gates get their animation state and map footprint; then sub_6C65F exe 0x62B0F puts the creatures on the map
    private void CreateActors()
    {
        var world = World;
        var visible = world.Resolver.Visible;
        var builder = world.Creation?.Builder;
        for (var index = 0; index < visible.Count && (visible.Get(index).Flags & VisibleObjects.InUse) != 0; index++)
        {
            var record = visible.Get(index);
            var template = -record.Owner;
            var portal = Portals.IsPortalIcon(template);
            if (!portal && (record.Flags & ClassMask) < PortalClass)
            {
                continue;
            }
            if (record.Owner >= 0 || builder is null)
            {
                continue;
            }
            var actor = builder.Build(template, index, -1, record.Flags & ClassMask, CreateFlags);
            if (actor == -1)
            {
                Probe?.Invoke($"build failed: template {template} at visible {index}");
                continue;
            }
            visible.SetOwner(index, (short)actor);
            if (!portal || world.Objects.Entry(actor) is not (ObjectKind.Item, var slot))
            {
                continue;
            }
            var state = world.Objects.Pool(ObjectKind.Item)![slot * ItemStride + CombatRecords.ItemSpecial];
            var entry = (state & 1) != 0 || (state & 2) != 0 ? 1 : 2;
            if ((state & 2) != 0)
            {
                state |= 1;
            }
            var animation = world.Actors.Animation(actor);
            if (world.Engine.Animations.Cache is { } cache && animation >= 0)
            {
                world.Engine.Animations.SetCommand(actor, (byte)cache.Selector(animation, entry));
            }
            world.Engine.Portals.Footprint(world.Map, actor, state);
        }
        for (var actor = PartyRoster.FirstOtherHandle; actor < ActorTable.Capacity; actor++)
        {
            if (world.Objects.Entry(actor).Kind == ObjectKind.Combatant)
            {
                var (x, y) = world.Actors.CachedPosition(actor);
                world.Placer.Place(actor, (ushort)((x >> 4 << 4) + 8), (ushort)((y >> 4 << 4) + 8));
            }
        }
    }

    // orig: sub_2E28E exe 0x2368E: every visible actor loses its bitmap cache index and a live animation slot becomes the deferred resource; the
    // animation tables are cleared
    private void ForgetBitmaps()
    {
        var world = World;
        var visible = world.Resolver.Visible;
        var cache = world.Engine.Animations.Cache;
        for (var index = 0; index < visible.Count; index++)
        {
            var owner = visible.Owner(index);
            if (owner < 0)
            {
                continue;
            }
            world.Actors.SetBitmapSlot(owner, -1);
            var animation = world.Actors.Animation(owner);
            if (animation > 0 && cache is not null)
            {
                world.Actors.SetAnimation(owner, (short)-cache.Resource(animation));
            }
        }
        cache?.Clear();
        world.Bitmaps.Clear();
    }

    // orig: sub_2F243 exe 0x24643: the region's wall art takes the bitmap cache's first slots (the scene opening calls it before the region setup, the rebuild after sub_2E28E)
    private void LoadWalls(int region) => World.Bitmaps.LoadRegionWalls(region);

    // orig: sub_315E0 exe 0x269E0, after the actors are made and before the first draw: the bitmap of every visible record, in record order
    private void LoadVisibleBitmaps()
    {
        var builder = World.Creation?.Builder;
        World.Bitmaps.LoadVisible(World.Resolver.Visible, template => builder?.TemplateBitmap(template));
    }

    /// <summary>
    /// Opens the scene of the current region (a game that starts or a scene that was never open): the party's statuses are normalised and, with no scene
    /// open yet, the region is set up (fresh when the visible list holds only the party), its actors made, the view centred on the selected member; a fresh region
    /// runs its master script and the party's members get their tile events.
    /// </summary>
    // orig: region_open_scene sub_277F3 exe 0x1CBF3 (force fresh), the maintainers' notes (not published) steps 3 and 4
    // orig: the routine's first step, after the heap probe sub_2932F (not modelled): with the visible count DS:1F72 at most 4 (unsigned compare) and the region DS:117C equal to 42, the
    // arena's introduction sub_60FBE(1) (StoryScenes.Show(Arena)) plays before anything else is done; the host's story scenes decide whether it is shown (none: the default host plays nothing)
    // DIVERGENCE: the display (the interface windows, cursors, palette cycles) is the host's; sub_6C1CC (the party of a new game, when the visible list is empty) is NewGame.CreateParty,
    // which the host gives as Regions.NewParty (GameSession)
    public void OpenScene(bool forceFresh)
    {
        var world = World;
        var visible = world.Resolver.Visible;
        if (visible.Count <= PartyRoster.Size && world.Region == ArenaRegion)
        {
            world.Scenes.Show(Cinematics.StoryScenes.Arena);
        }
        var combat = world.Objects.Pool(ObjectKind.Combatant)!;
        var stride = world.Objects.Layout.Stride(ObjectKind.Combatant);
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            // orig: a party member with a status whose life byte (+0x1C) is 0 becomes alive
            var at = member * stride;
            if (BinaryPrimitives.ReadInt16LittleEndian(combat.AsSpan(at + 6)) != 0 && (sbyte)combat[at + 0x1C] == 0)
            {
                combat[at + 0x1C] = 1;
            }
        }
        if (world.SceneMode != SceneModes.None)
        {
            return;
        }
        var few = visible.Count <= PartyRoster.Size;
        // a game with no party on the map (visible count 0) makes the preset party in the region setup: NewParty (sub_6C1CC)
        world.SceneMode = SceneModes.Running;
        world.WorldEnabled = true;
        world.Engine.Animations.Rebuild();
        LoadWalls(world.Region);
        Setup(world.Region, few, few || forceFresh);
        CreateActors();
        LoadVisibleBitmaps();
        Host.RebuildScene(world.Region, few);
        world.Engine.View.CenterOn(world.Registers.SelectedActor, 1);
        world.Engine.Input.Set(1);
        if (few)
        {
            RunMaster(world.Region);
        }
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (world.Objects.Entry(member).Kind != ObjectKind.Combatant)
            {
                continue;
            }
            world.Registers.EventActor = (short)member;
            var (x, y) = world.Actors.CachedPosition(member);
            world.MovementHost.Moved(member, x >> 4, y >> 4, world.Registers.SelectedActor == member ? 0 : 1);
        }
        StartSceneCycles();
    }

    /// <summary>The four colour cycles every opened scene starts: slot, first colour, colours, rate.</summary>
    // orig: sub_277F3 exe 0x1CECF..0x1CF0B (symbolic assembly, the last calls before its epilogue, only on the path that opened the scene): vga_start_cycle(0, 1, 5, 2),
    // (1, 6, 5, 2), (2, 11, 5, 1), (3, 240, 9, 2); the arguments read from the pushes as sub_33307 takes them ([bp+6] slot, +8 first, +10 colours, +12 rate)
    private static readonly (int Slot, byte First, byte Count, ushort Rate)[] SceneCycles = [(0, 1, 5, 2), (1, 6, 5, 2), (2, 11, 5, 1), (3, 240, 9, 2)];

    // orig: the same four calls, each on the service's table (slots 4 and 5 are the region's own, started by the setup)
    // UNVERIFIED: no original case for the table; the original frames show the effect (slot 2 stepped once: entries 11..15 rotated)
    private void StartSceneCycles()
    {
        foreach (var (slot, first, count, rate) in SceneCycles)
        {
            CycleService.Start(slot, first, count, rate);
        }
    }

    /// <summary>Runs a region's master script: name 0x24, the spatial and nonpersistent registrations cleared, MAS region entry 0.</summary>
    // orig: region_run_master sub_139D0 exe 0x8DD0
    public void RunMaster(int region)
    {
        var world = World;
        world.Registers.RegionContext = (short)region;
        if (Script is null)
        {
            return;
        }
        var triggers = world.Triggers;
        foreach (var list in new[] { TriggerList.MoveTile, TriggerList.DoorTile, TriggerList.MoveBox, TriggerList.DoorBox })
        {
            triggers.Empty(list);
        }
        foreach (var list in new[] { TriggerList.Use, TriggerList.Attack, TriggerList.Look, TriggerList.DoorAction, TriggerList.Talk })
        {
            triggers.FlushNonPersistent(list);
        }
        triggers.FlushNonPersistentTwoKey(TriggerList.UseWith);
        Script(region, 0, MasterScript);
    }
}
