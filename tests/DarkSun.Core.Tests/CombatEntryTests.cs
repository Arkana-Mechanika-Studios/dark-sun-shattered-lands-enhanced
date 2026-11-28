using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// Entering combat and the story fight: Request 14 (exe 0x80F19) and its companion (0x810DC), world_prepare_combat (0x6A6BB) with
/// the promotion (0x6BB13), the gate (0x594DF), the nearby query (sub_612E0), the first hostile (0x59C79) and the combat music
/// (0x62F2A). Expectations are worked out by hand from the matched C and the assembly; the original has no captured case for them
/// (oracle/contracts/requests holds only the spawn helper 0x811C5).
/// </summary>
public sealed class CombatEntryTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;
    private const int Allegiance = 29;
    private const int Status = 28;

    private sealed class Recorder : ScriptMovementHost
    {
        public Recorder()
            : base(() => null!)
        {
        }

        public int Prepared { get; private set; }

        public override void PrepareTeleport() => Prepared++;
    }

    /// <summary>Creates the story creatures on the handles 42..45 in turn, with the external id a template gives.</summary>
    private sealed class Factory(World world, int failTemplate = 0) : IActorFactory
    {
        private readonly Queue<int> _handles = new([42, 43, 44, 45]);

        public List<(int Template, int X, int Y)> Created { get; } = [];

        public (int Result, int? Footprint) CheckTemplate(int handle, int template, int placementClass) => (0, 0);

        public int Create(int template, int pixelX, int pixelY, int placementClass)
        {
            if (template == failTemplate)
            {
                return -1;
            }
            var handle = _handles.Dequeue();
            Created.Add((template, pixelX, pixelY));
            world.Place(handle, pixelX >> 4, pixelY >> 4);
            BinaryPrimitives.WriteInt16LittleEndian(world.Combat.AsSpan(handle * CombatStride + 6), (short)-template);
            return handle;
        }

        public void Reclaim(int level)
        {
        }
    }

    private sealed class World
    {
        public byte[] Combat { get; } = new byte[80 * CombatStride];
        public byte[] Characters { get; } = new byte[20 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Records { get; } = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        public byte[] MapBytes { get; } = new byte[RegionGrid.Cells];
        public ObjectStore Store { get; }
        public GameWorld Game { get; }
        public Recorder Movement { get; } = new();

        public World()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
            offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = Allegiance;
            var types = new byte[ObjectLayout.FieldCount];
            types[72] = 0x12;
            types[74] = 0x10;
            Store = new ObjectStore(new ObjectLayout(offsets, types, [21, CombatStride, 1, CharacterStride, 1]), Catalog,
                [new byte[21], Combat, null, Characters, null]);
            var actors = new ActorTable(Records);
            var registers = new WorldRegisters();
            Game = new GameWorld(Store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Map = new RegionGrid(MapBytes),
                MovementHost = Movement,
            };
            for (var member = 0; member < 4; member++)
            {
                Combatant(member, member, 1, 0);
                Place(member, 30 + member, 10);
                BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(member * CombatStride + 6), (short)(-1 - member));
            }
            for (var handle = 42; handle < 46; handle++)
            {
                Combatant(handle, handle, 0, 0);     // the story creatures' records, taken when they are made
                Catalog[handle * 3] = 0;
            }
        }

        public void Combatant(int handle, int index, int allegiance, int status)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)index);
            Combat[index * CombatStride + Allegiance] = (byte)allegiance;
            Combat[index * CombatStride + Status] = (byte)status;
        }

        public void Place(int handle, int tileX, int tileY) => Game.Actors.SetCachedPosition(handle, (ushort)(tileX * 16 + 8), (ushort)(tileY * 16 + 8));

        public void Story(Factory factory)
        {
            var free = Game.Resolver.FreeLists;
            foreach (var handle in new[] { 150, 151, 152 })
            {
                free.Push(handle, CatalogList.Actors);
            }
            Game.Cloning = new ActorCloning(free, Game.Resolver, Game.Registers, new PlacementSearch(() => Game.Map, Game.Engine.View), factory);
            // the story creatures' handles hold their catalog entries from the moment they are made
            foreach (var handle in new[] { 42, 43, 44, 45 })
            {
                Catalog[handle * 3] = (byte)ObjectKind.Combatant;
                BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
            }
        }
    }

    [Fact]
    public void RequestFourteenPlacesTheFourCreaturesAndStartsTheFight()
    {
        var world = new World();
        var factory = new Factory(world);
        world.Story(factory);
        world.Game.Engine.Music.CombatTable.Cells[0] = 171;       // id 171 (-171 is the second creature) -> track 9
        world.Game.Engine.Music.CombatTable.Cells[0x14] = 9;
        world.Game.Engine.Music.Driver.Transition = 0;
        world.Game.Engine.Music.Driver.TrackLimits = [40];

        Assert.Equal(0, world.Game.Request(14, 0, 0, 0));

        Assert.Equal(1, world.Movement.Prepared);
        // the selected name is 0, at tile (30, 10); the offsets are (-3,18) (3,18) (3,16) (3,20)
        Assert.Equal([(296, 27 * 16 + 8, 28 * 16 + 8), (171, 33 * 16 + 8, 28 * 16 + 8), (269, 33 * 16 + 8, 26 * 16 + 8), (269, 33 * 16 + 8, 30 * 16 + 8)],
            factory.Created);
        Assert.Equal([1, 2, 2, 2], new[] { 42, 43, 44, 45 }.Select(h => (int)world.Combat[h * CombatStride + Allegiance]));
        Assert.Equal(0x19, world.Combat[42 * CombatStride + 35]);
        Assert.Equal(new byte[] { 4, 4, 4, 4 }, Enumerable.Range(0, 4).Select(m => world.Combat[m * CombatStride + Allegiance]).ToArray());
        // centred on the first creature at (440, 456): (440 - 160) and (456 - 100) rounded down to 8
        Assert.Equal((280, 352), (world.Game.Engine.View.X, world.Game.Engine.View.Y));
        // the gate: the first creature (allegiance 1) has hostile ones within 24 in sight; no party member has bit 1 now, so the
        // selected name's own record (allegiance 4) lets the fight start
        Assert.Equal(1, world.Game.Registers.Mode);
        // the first hostile (lowest handle with bit 2) is 43 (template 171): track 9
        Assert.Equal(9, world.Game.Engine.Music.Driver.QueuedTrack);
    }

    [Fact]
    public void TheFirstCreatureMarksItsCharacterWhenItHasOne()
    {
        var world = new World();
        world.Story(new Factory(world));
        BinaryPrimitives.WriteUInt16LittleEndian(world.Combat.AsSpan(42 * CombatStride + 4), 7);
        world.Game.Request(14, 0, 0, 0);
        Assert.Equal((0xFD, 0x19), (world.Characters[7 * CharacterStride + 39], world.Characters[7 * CharacterStride + 28]));
        Assert.Equal(0x19, world.Combat[42 * CombatStride + 35]);

        var other = new World();
        other.Story(new Factory(other));
        BinaryPrimitives.WriteUInt16LittleEndian(other.Combat.AsSpan(42 * CombatStride + 4), 9999);     // no character: untouched
        other.Game.Request(14, 0, 0, 0);
        Assert.All(other.Characters, b => Assert.Equal(0, b));
    }

    [Fact]
    public void WhenTheFirstSpawnFailsTheOtherThreeAreMadeAndTheCameraStepFails()
    {
        var world = new World();
        var factory = new Factory(world, failTemplate: 296);
        world.Story(factory);
        // nothing guards the camera against 9999: the original reads the actor table beyond its end (a fatal error here)
        Assert.Throws<ScriptFatalException>(() => world.Game.Request(14, 0, 0, 0));
        Assert.Equal(new byte[] { 4, 4, 4, 4 }, Enumerable.Range(0, 4).Select(m => world.Combat[m * CombatStride + Allegiance]).ToArray());
        Assert.Equal([171, 269, 269], factory.Created.Select(c => c.Template));
        Assert.Equal(0, world.Game.Registers.Mode);
    }

    [Fact]
    public void PromotionsMoveEveryCombatantAboveFortyEightEvenWhenTheGateRefuses()
    {
        var world = new World();
        world.Combatant(60, 60, 0, 0);
        world.Combatant(100, 61, 0, 0);
        world.Combatant(47, 62, 0, 0);
        foreach (var slot in new[] { 22, 21, 20 })
        {
            world.Game.Resolver.FreeLists.Push(slot, CatalogList.OrderSlots);
        }
        world.Place(60, 1, 1);
        world.Place(100, 2, 2);

        world.Game.Combat.Prepare(5, 5);

        Assert.Equal(0, world.Game.Registers.Mode);                        // no creature of party allegiance has a hostile near
        Assert.Equal((ObjectKind.Combatant, 60), world.Store.Entry(20));   // handle 60 went to the first free slot, its record stays
        Assert.Equal((ObjectKind.Combatant, 61), world.Store.Entry(21));
        Assert.Equal(ObjectKind.None, world.Store.Entry(60).Kind);
        Assert.Equal(ObjectKind.None, world.Store.Entry(100).Kind);
        Assert.Equal((ObjectKind.Combatant, 62), world.Store.Entry(47));   // below 48 it stays
        Assert.Equal((16 * 1 + 8, 16 * 1 + 8), (world.Game.Actors.CachedPosition(20).X, world.Game.Actors.CachedPosition(20).Y));
    }

    [Fact]
    public void NothingFurtherHappensWhenCombatIsAlreadyOn()
    {
        var world = new World();
        world.Combatant(10, 10, 2, 0);
        world.Place(10, 31, 10);
        world.Game.Registers.Mode = 7;
        world.Game.Engine.Music.CombatTable.Cells[0] = 1;
        world.Game.Engine.Music.Driver.Transition = 0;
        world.Game.Engine.Music.Driver.TrackLimits = [40];
        world.Game.Combat.Prepare(30, 10);
        Assert.Equal(7, world.Game.Registers.Mode);
        Assert.Equal(0, world.Game.Engine.Music.Driver.QueuedTrack);
        Assert.True(world.Game.Combat.CanStart());                          // the gate would have passed
    }

    [Theory]
    [InlineData(2, 0, 0, true)]      // a hostile near, a party member in condition (status 2)
    [InlineData(3, 0, 0, false)]     // status 3 is not in condition, and the selected record lacks bit 4
    [InlineData(3, 4, 0, true)]      // bit 4 on pool record 5, which the selected name 5 indexes directly
    [InlineData(3, 0, 4, false)]     // bit 4 on pool record 20, which the catalog names for handle 5, does not count
    public void TheGateNeedsAMemberInConditionOrTheSelectedFlag(int status, int directFlags, int catalogFlags, bool expected)
    {
        var world = new World();
        for (var member = 1; member < 4; member++)
        {
            world.Combat[member * CombatStride + Allegiance] = 0;           // only member 0 has party allegiance
        }
        world.Combat[Status] = (byte)status;
        world.Combatant(9, 9, 2, 0);
        world.Place(9, 32, 10);
        world.Combatant(5, 20, catalogFlags, 0);                           // handle 5 lives in pool record 20
        world.Combat[5 * CombatStride + Allegiance] = (byte)directFlags;
        world.Game.Registers.SelectedActor = 5;
        Assert.Equal(expected, world.Game.Combat.CanStart());
    }

    [Fact]
    public void TheGateSkipsHiddenActorsFarHostilesAndWalledOffOnes()
    {
        var world = new World();
        world.Combatant(9, 9, 2, 0);
        world.Place(9, 32, 10);
        Assert.True(world.Game.Combat.CanStart());
        world.Records[0] = 0x80;                                            // member 0 is flag 80: not counted, not a source
        for (var member = 1; member < 4; member++)
        {
            world.Combat[member * CombatStride + Allegiance] = 0;
        }
        Assert.False(world.Game.Combat.CanStart());
        world.Records[0] = 0;
        world.Place(9, 60, 10);                                             // 30 tiles away
        Assert.False(world.Game.Combat.CanStart());
        world.Place(9, 32, 10);
        world.MapBytes[10 * RegionGrid.Width + 31] = RegionGrid.Flag80;     // a wall between
        Assert.False(world.Game.Combat.CanStart());
    }

    [Fact]
    public void TheNearbyQuerySortsByDistanceAndAppliesItsFilters()
    {
        var world = new World();
        world.Combatant(10, 10, 2, 0);
        world.Place(10, 36, 10);                                            // distance 6
        world.Combatant(11, 11, 2, 2);
        world.Place(11, 32, 10);                                            // distance 2, status 2: counts
        world.Combatant(12, 12, 2, 3);
        world.Place(12, 31, 10);                                            // status 3: out
        world.Combatant(13, 13, 1, 0);
        world.Place(13, 31, 10);                                            // allegiance 1 is not in mask 2
        world.Combatant(14, 14, 2, 0);
        world.Place(14, 36, 10);                                            // distance 6 again
        world.Combatant(15, 15, 6, 0);
        world.Place(15, 60, 10);                                            // 30 away: out
        var found = world.Game.Combat.Nearby(30, 10, 2, 24, true);
        // an equal distance goes before the earlier one (the original's halving search stops at the first not-below)
        Assert.Equal([(11, 2), (14, 6), (10, 6)], found);
        Assert.Equal(3, world.Game.Combat.Nearby(30, 10, 2, 24, false).Count);
        world.MapBytes[10 * RegionGrid.Width + 34] = RegionGrid.Flag80;
        Assert.Equal([(11, 2)], world.Game.Combat.Nearby(30, 10, 2, 24, true));
        Assert.Equal(3, world.Game.Combat.Nearby(30, 10, 2, 24, false).Count);      // the sight test is off
    }

    [Fact]
    public void TheFirstHostileIsTheFirstHandleNotTheNearest()
    {
        var world = new World();
        Assert.Equal(320, world.Game.Combat.FirstHostile(30, 10));
        world.Combatant(100, 20, 2, 0);
        world.Place(100, 31, 10);
        world.Combatant(8, 21, 3, 0);
        world.Place(8, 45, 10);                                             // farther, lower handle
        Assert.Equal(8, world.Game.Combat.FirstHostile(30, 10));
        world.Place(8, 56, 10);                                             // beyond 24
        Assert.Equal(100, world.Game.Combat.FirstHostile(30, 10));
        world.Place(100, 35, 10);
        world.MapBytes[10 * RegionGrid.Width + 33] = RegionGrid.Flag80;     // a wall in the way
        Assert.Equal(320, world.Game.Combat.FirstHostile(30, 10));
    }

    [Fact]
    public void CombatMusicFollowsTheTableTheDefaultAndTheGates()
    {
        var world = new World();
        var music = world.Game.Engine.Music;
        music.Driver.Transition = 0;
        music.Driver.TrackLimits = [40];
        world.Combatant(10, 10, 2, 0);
        BinaryPrimitives.WriteInt16LittleEndian(world.Combat.AsSpan(10 * CombatStride + 6), -300);   // the template 300
        var cells = music.CombatTable.Cells;
        cells[0] = 7;                                                      // ids: 7, 300, then 0
        cells[2] = 0x2C;
        cells[3] = 0x01;
        cells[0x14 + 2] = 12;                                              // the track of the second id
        cells[0x28] = 3;                                                   // the default
        world.Game.Combat.SelectMusic(10);
        Assert.Equal(12, music.Driver.QueuedTrack);
        Assert.Equal(0, music.RequestedTrack);                              // the Request 16 cache is bypassed

        BinaryPrimitives.WriteInt16LittleEndian(world.Combat.AsSpan(10 * CombatStride + 6), -301);
        world.Game.Combat.SelectMusic(10);
        Assert.Equal(3, music.Driver.QueuedTrack);                         // not found: the default

        music.Driver.QueuedTrack = 0;
        music.Enabled = false;
        world.Game.Combat.SelectMusic(10);
        Assert.Equal(0, music.Driver.QueuedTrack);
        music.Enabled = true;
        world.Game.Combat.SelectMusic(320);                                // no hostile found: 320 is no combatant
        Assert.Equal(0, music.Driver.QueuedTrack);
    }

    [Fact]
    public void TheMusicScanRunsFourteenWordsIntoTheTrackBytes()
    {
        var table = new CombatMusicTable();
        for (var i = 0; i < 10; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(table.Cells.AsSpan(2 * i), (short)(100 + i));
        }
        table.Cells[0x14] = 0x2C;                                          // word 10 is 300
        table.Cells[0x15] = 0x01;
        table.Cells[0x28] = 5;
        Assert.Equal(5, table.TrackFor(300));                              // found at index 10, whose track byte is the default's cell
        Assert.Equal(5, table.TrackFor(999));
        Assert.Equal(0, new CombatMusicTable().TrackFor(1));               // an empty table: the default byte, 0
    }

    [Fact]
    public void TheCompanionEndsTheEncounterOnlyWhenTheSelectedRecordHasAllegianceFour()
    {
        var world = new World();
        world.Story(new Factory(world));
        world.Game.Request(14, 0, 0, 0);
        var removed = new List<(int Visible, int Mode, uint Flags)>();
        var story = world.Game.Story!;
        story.Remove = (visible, mode, flags) => removed.Add((visible, mode, flags));
        // each story creature has a visible index of its handle + 100, and an external id the templates' negation
        foreach (var (handle, id) in new[] { (42, -296), (43, -171), (44, -269), (45, -269) })
        {
            BinaryPrimitives.WriteInt16LittleEndian(world.Combat.AsSpan(handle * CombatStride + 6), (short)id);
            world.Game.Actors.SetVisibleIndex(handle, (short)(handle + 100));
        }

        world.Game.Registers.SelectedActor = 2;
        world.Game.Engine.View.X = 999;
        story.End();

        Assert.Equal(new byte[] { 1, 1, 1, 1 }, Enumerable.Range(0, 4).Select(m => world.Combat[m * CombatStride + Allegiance]).ToArray());
        Assert.Equal((360, 64), (world.Game.Engine.View.X, world.Game.Engine.View.Y));    // centred on member 2 at tile (32, 10)
        Assert.Equal([(142, 1, 1u), (143, 1, 1u), (144, 1, 1u), (145, 1, 1u)], removed);

        removed.Clear();
        story.End();                                                        // the record now has allegiance 1: nothing more
        Assert.Empty(removed);
    }

    [Fact]
    public void TheCompanionRemovesTheStoryActorsThroughTheWorldsRemoval()
    {
        var world = new World();
        world.Story(new Factory(world));
        world.Game.Request(14, 0, 0, 0);
        var visible = world.Game.Resolver.Visible;
        var handles = new[] { (42, -296), (43, -171), (44, -269), (45, -269) };
        foreach (var (handle, id) in handles)
        {
            BinaryPrimitives.WriteInt16LittleEndian(world.Combat.AsSpan(handle * CombatStride + 6), (short)id);
        }
        visible.Count = 0;
        foreach (var (handle, _) in handles)
        {
            visible.Set(visible.Count, new VisibleRecord((ushort)(handle * 16), (ushort)(handle * 16), 0, VisibleObjects.InUse, (short)handle));
            world.Game.Actors.SetVisibleIndex(handle, (short)visible.Count);
            visible.Count++;
        }
        world.Game.Registers.SelectedActor = 2;
        world.Game.Story!.End();                                            // the encounter's own Remove is the world's
        Assert.Equal(0, visible.Count);
        Assert.All(handles, h => Assert.Equal(0xFF, world.Game.Actors.Flags(h.Item1)));
    }

    [Fact]
    public void TheCompanionTestsThePoolRecordOfTheSelectedNameDirectly()
    {
        var world = new World();
        world.Story(new Factory(world));
        world.Combatant(5, 20, 1, 0);                                       // handle 5 is pool record 20
        world.Combat[5 * CombatStride + Allegiance] = 4;                    // but the test reads pool record 5
        world.Game.Registers.SelectedActor = 5;
        world.Place(5, 40, 40);
        var story = world.Game.Story!;
        story.Remove = (_, _, _) => { };
        story.End();
        Assert.Equal(new byte[] { 1, 1, 1, 1 }, Enumerable.Range(0, 4).Select(m => world.Combat[m * CombatStride + Allegiance]).ToArray());
        Assert.Equal(4, world.Combat[5 * CombatStride + Allegiance]);       // the selected record itself is not among the first four
        Assert.Equal((40 * 16 + 8 - 160) & ~7, world.Game.Engine.View.X);   // centred on handle 5
    }
}
