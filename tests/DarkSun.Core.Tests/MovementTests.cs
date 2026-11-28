using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// Movement orders and teleports: the order issuer, Hunt, Flee, Follow, Go, GoToTile, Wait, ReadOrderKind, Teleport, actor placement.
/// Expectations are worked out by hand from the original's code (exe 0x1F86A, 0x26A43, 0x6AA8F, 0x6AC07, 0xB67E and the handlers).
/// </summary>
public sealed class MovementTests
{
    private const int Combatants = 10;
    private const int Outsider = 60;

    private sealed class Library(params byte[][] chunks) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => type == ScriptMachine.Gpl && chunk >= 1 && chunk <= chunks.Length ? chunks[chunk - 1] : null;
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private sealed class Host : IMovementHost
    {
        public List<string> Calls { get; } = [];
        public bool TransferWorks { get; set; } = true;
        public void Moved(int actor, int x, int y, int mode) => Calls.Add($"moved {actor} {x} {y} {mode}");
        public void PrepareTeleport() => Calls.Add("prepare");
        public void Refresh() => Calls.Add("refresh");
        public void PostPlacement(byte service) => Calls.Add($"post {service}");
        public bool TransferToRegion(int actor, int region, int pixelX, int pixelY)
        {
            Calls.Add($"transfer {actor} {region} {pixelX} {pixelY}");
            return TransferWorks;
        }
        public void ChangeRegion(int region, int tileX, int tileY) => Calls.Add($"region {region} {tileX} {tileY}");
    }

    /// <summary>
    /// Combatants 0..9 (external id -(100 + handle); the combat record holds the character reference at +4, the id at +6 and the
    /// allegiance at +29), one character with a size byte, and an outsider at handle 60; order slots 20 and 21 are free. Every actor
    /// stands on tile (handle, handle) at the pixel centre, and the map is open ground.
    /// </summary>
    private static (ScriptMachine Machine, GameWorld World, Host Host, byte[] Combat) Game(byte footprint = 0, params byte[][] chunks)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = 29;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        types[74] = 0x11;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[(Combatants + 1) * 58];
        foreach (var handle in Enumerable.Range(0, Combatants).Append(Outsider))
        {
            var record = handle == Outsider ? Combatants : handle;
            catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(record * 58 + 6), (short)(-100 - handle));
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(record * 58 + 4), 0);
        }
        var character = new byte[71];
        character[61] = footprint;
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, combat, null, character, null]);
        var actorRecords = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        var actors = new ActorTable(actorRecords);
        foreach (var handle in Enumerable.Range(0, Combatants).Append(Outsider))
        {
            actors.SetCachedPosition(handle, (ushort)(handle % 100 * 16 + 8), (ushort)(handle % 100 * 16 + 8));
        }
        var registers = new WorldRegisters { Mode = 2 };
        var freeLists = new CatalogFreeLists(store);
        foreach (var free in new[] { 21, 20 })
        {
            freeLists.Push(free, CatalogList.OrderSlots);
        }
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), freeLists, new VisibleObjects(), registers,
            NoEffectReferences.Instance);
        var host = new Host();
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            MovementHost = host,
        };
        var machine = new ScriptMachine(new Library(chunks), new ScriptHost(registers, store, new NoText(), world, () => 0));
        return (machine, world, host, combat);
    }

    private static void Run(ScriptMachine machine) => machine.Run(1, 0, ScriptMachine.Gpl);

    [Fact]
    public void GoxyWritesTheTileTheKindTheListAndTheHeaderAndKeepsTheOperandsAsTiles()
    {
        var (machine, world, _, _) = Game(0, [0x3C, 0x00, 62, 0x00, 44, 0x00, 3]);   // GoToTile 62, 44, actor 3
        Run(machine);
        var orders = world.Orders;
        Assert.Equal((62, 44, OrderKind.Coordinate), (orders.Target(3), BinaryPrimitives.ReadInt16LittleEndian(orders.Record(3)[2..]), orders.Kind(3)));
        Assert.Equal(3, orders.Head);
        Assert.Equal(new short[] { 62, 44, 15 }, Enumerable.Range(0, 3).Select(i => BinaryPrimitives.ReadInt16LittleEndian(orders.Headers[(3 * 6 + 2 * i)..])).ToArray());
    }

    [Fact]
    public void GoLooksTheTargetUpAsASelectorAndStoresTheFirstMatchAndAMissingTargetEndsTheIssue()
    {
        var (machine, world, _, _) = Game(0, [0x3A, 0x91, 0x00, 107, 0x00, 5]);       // Go NAME(-107), actor 5
        Run(machine);
        Assert.Equal((7, OrderKind.Go), (world.Orders.Target(5), world.Orders.Kind(5)));
        var (missing, other, _, _) = Game(0, [0x3A, 0x91, 0x00, 190, 0x00, 5]);       // nobody has id -190
        Run(missing);
        Assert.Equal((0, OrderKind.None, -1), (other.Orders.Target(5), other.Orders.Kind(5), (int)other.Orders.Head));
    }

    [Fact]
    public void FollowFleeAndWaitIssueTheirKinds()
    {
        var (machine, world, _, _) = Game(0, [0x37, 0x00, 4, 0x00, 6,       // Follow 4, actor 6
                                             0x36, 0x00, 8,                // Flee actor 8 (its operands stay 0)
                                             0x62, 0x00, 9]);              // Wait actor 9
        Run(machine);
        var orders = world.Orders;
        Assert.Equal((OrderKind.Follow, 4), (orders.Kind(6), (int)orders.Target(6)));
        Assert.Equal((OrderKind.Flee, 0), (orders.Kind(8), (int)orders.Target(8)));
        Assert.Equal((OrderKind.Wait, 0), (orders.Kind(9), (int)orders.Target(9)));     // a wait keeps its operands as they are
        Assert.Equal(9, orders.Head);
    }

    [Fact]
    public void HuntTargetsTheSelectedObjectAndMakesOnlyANonPartyActorHostile()
    {
        var (machine, world, _, combat) = Game(0, [0x08, 0x00, 7,            // Hunt actor 7
                                                 0x08, 0x00, 2]);           // Hunt actor 2 (a party slot)
        world.Registers.SelectedActor = 1;
        Run(machine);
        Assert.Equal((OrderKind.Hunt, 1), (world.Orders.Kind(7), (int)world.Orders.Target(7)));
        Assert.Equal(2, combat[7 * 58 + 29]);                                 // allegiance 2
        Assert.Equal((OrderKind.Hunt, 0), (world.Orders.Kind(2), (int)combat[2 * 58 + 29]));
    }

    [Fact]
    public void AnActorAboveFortyEightIsMovedToAnOrderSlotBeforeItsOrderIsWritten()
    {
        var (machine, world, _, _) = Game(0, [0x62, 0x00, Outsider]);          // Wait actor 60
        Run(machine);
        Assert.Equal(OrderKind.Wait, world.Orders.Kind(20));
        Assert.Equal(20, world.Orders.Head);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(Outsider).Kind);
    }

    [Fact]
    public void ReadordersReportsTheLowByteOfTheKindAndZeroAboveFortySlots()
    {
        var (machine, world, _, _) = Game(0, [0x3D, 0x00, 4]);                 // ReadOrderKind 4
        world.Orders.SetOrder(4, 0, 0, 0x1234);
        Run(machine);
        Assert.Equal(0x34, machine.Accumulator);
        var (above, aboveWorld, _, _) = Game(0, [0x3D, 0x00, 48]);
        Run(above);
        Assert.Equal(0, above.Accumulator);
        Assert.Equal(0, aboveWorld.ReadOrderKind(48));
    }

    [Fact]
    public void OrdersOutsideCombatPlanTheirRouteAtOnce()
    {
        var (machine, world, host, _) = Game(0, [0x3C, 0x00, 3, 0x00, 9, 0x00, 3]);     // GoToTile 3, 9, actor 3: six tiles south
        world.Registers.Mode = 0;
        Run(machine);
        var record = world.Paths.Record(3);
        Assert.Equal(4, record[17]);                                                       // the first step: south
        Assert.Equal(new byte[] { 4, 4, 4, 4, 4, 8, 0xFF }, record[..7].ToArray());        // five more steps south, the end mark and the end
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0xFF }, record[7..16].ToArray().Select(b => (int)b).ToArray());   // the rest: the frame's words (zero here)
        Assert.Equal((3, 9, 3, 3), (world.Paths.Destination(3).X, world.Paths.Destination(3).Y, world.Paths.Start(3).X, world.Paths.Start(3).Y));
        Assert.Equal(OrderKind.Coordinate, world.Orders.Kind(3));
        Assert.Empty(host.Calls);                                                          // planning moves nobody: no tile event
    }

    [Fact]
    public void AnOrderOnAnActorStandingOnItsTileEndsItsRoute()
    {
        var (machine, world, _, _) = Game(0, [0x3C, 0x00, 3, 0x00, 3, 0x00, 3]);         // GoToTile 3, 3, actor 3: where it is
        world.Registers.Mode = 0;
        world.Paths.SetDirection(3, 5);
        Run(machine);
        Assert.Equal(PathTable.NoDirection, world.Paths.Direction(3));
    }

    [Fact]
    public void ARunningRouteGivesItsNextStepEachTimeAndNotesTheTile()
    {
        var (_, world, host, _) = Game();
        world.Registers.Mode = 0;
        world.Registers.SelectedActor = 2;
        world.Orders.SetOrder(3, 3, 9, OrderKind.Coordinate);
        world.PathService.Run(3, initialize: true);
        host.Calls.Clear();
        Assert.Equal(3, world.PathService.Run(3, initialize: false));
        Assert.Equal((4, 1), (world.Paths.Direction(3), (int)world.Paths.Cursor(3)));      // the first step was the planned direction, the next is read now
        Assert.Equal(["moved 3 3 3 1"], host.Calls);                                       // a party member that is not the selected one: mode 1
        Assert.Equal(3, world.Registers.Target);
        world.Registers.SelectedActor = 3;
        world.PathService.Run(3, initialize: false);
        Assert.Equal(4, world.PathService.SelectedDirection);
    }

    [Fact]
    public void PlacingAnActorMovesItsPositionAndSpriteOriginAndRecordsThePartyTile()
    {
        var (_, world, _, _) = Game();
        world.Actors.RecordBytes(2)[7] = 9;                                      // anchor X
        world.Actors.RecordBytes(2)[8] = 22;                                     // anchor Y
        world.Actors.RecordBytes(2)[13] = 3;                                     // height
        world.Actors.RecordBytes(2)[0] = 0x20;
        world.Resolver.Visible.Set(0, new VisibleRecord(40, 40, 3, 0x08 | 5, 2));
        world.Resolver.Visible.Count = 1;
        world.Actors.SetVisibleIndex(2, 0);

        world.Placer.Place(2, 1000, 712);

        Assert.Equal((1000, 712), world.Actors.CachedPosition(2));
        Assert.Equal((991, 712 - 22 - 3), world.Actors.SpriteOrigin(2));
        Assert.Equal(new VisibleRecord(1000, 712, 3, 0x08 | 5 | 0x40, 2), world.Resolver.Visible.Get(0));
        Assert.Equal(0, world.Actors.Flags(2) & 0x20);
        Assert.Equal(((short)62, (short)44), world.Placer.PartyTiles[2]);
    }

    [Fact]
    public void AFootprintMovesWithTheActorOnTheLiveMap()
    {
        var (_, world, _, _) = Game(footprint: 0x0A);                            // half width 2, depth 1
        world.Resolver.Visible.Set(0, new VisibleRecord(40, 40, 0, 0x08, 5));
        world.Resolver.Visible.Count = 1;
        world.Actors.SetVisibleIndex(5, 0);
        world.Actors.SetCachedPosition(5, 5 * 16 + 8, 5 * 16 + 8);
        var map = world.Map!;
        foreach (var (x, y) in new[] { (3, 5), (7, 4), (4, 5) })
        {
            RegionGrid.SetFlag(map, x, y, ActorPlacer.OccupiedMask);
        }

        world.Placer.Place(5, 20 * 16 + 4, 30 * 16 + 4);

        Assert.Equal(0, map[3, 5] | map[7, 4] | map[4, 5]);                      // the old footprint (x 3..7, y 4..5) is cleared
        Assert.Equal(ActorPlacer.OccupiedMask, map[18, 30] & ActorPlacer.OccupiedMask);
        Assert.Equal(ActorPlacer.OccupiedMask, map[22, 29] & ActorPlacer.OccupiedMask);
        Assert.Equal(0, map[17, 30] | map[23, 29]);
    }

    [Fact]
    public void AnActorWithNoVisibleRecordIsPlacedWithoutTouchingTheList()
    {
        // the region opening (sub_6C65F) places every combatant from handle 5, also one off the visible list (index -1, as actors 42..44 of the region 02 save)
        var (_, world, _, _) = Game(footprint: 0x0A);
        world.Resolver.Visible.Set(0, new VisibleRecord(40, 40, 0, 0x08, 6));
        world.Resolver.Visible.Count = 1;
        world.Actors.SetVisibleIndex(5, -1);
        world.Actors.RecordBytes(5)[7] = 9;                                      // anchor X
        world.Actors.RecordBytes(5)[8] = 22;                                     // anchor Y
        world.Actors.RecordBytes(5)[0] = 0x20 | 0x10;
        world.Actors.SetCachedPosition(5, 5 * 16 + 8, 5 * 16 + 8);
        var map = world.Map!;
        RegionGrid.SetFlag(map, 5, 5, ActorPlacer.OccupiedMask);

        world.Placer.Place(5, 20 * 16 + 8, 30 * 16 + 8);

        Assert.Equal((20 * 16 + 8, 30 * 16 + 8), world.Actors.CachedPosition(5));
        Assert.Equal((20 * 16 + 8 - 9, 30 * 16 + 8 - 22), world.Actors.SpriteOrigin(5));
        Assert.Equal(0x10, world.Actors.Flags(5));                                 // flag 0x20 cleared, the others kept
        Assert.Equal(-1, world.Actors.VisibleIndex(5));
        Assert.Equal(new VisibleRecord(40, 40, 0, 0x08, 6), world.Resolver.Visible.Get(0));
        Assert.Equal(1, world.Resolver.Visible.Count);
        Assert.Equal(0, map[5, 5] & ActorPlacer.OccupiedMask);                    // the footprint moved
        Assert.Equal(ActorPlacer.OccupiedMask, map[20, 30] & ActorPlacer.OccupiedMask);
    }

    [Fact]
    public void TportWithAPositiveActorPlacesItAtTheTileCentreAndRunsTheOriginalsServices()
    {
        var (machine, world, host, _) = Game(0, [0x5E, 0x00, 7, 0x00, 0, 0x00, 30, 0x00, 40, 0x00, 0]);   // Teleport 7, region 0, 30, 40, 0
        world.Orders.SetOrder(7, 0, 0, 13);
        world.Paths.SetDirection(7, 3);
        Run(machine);
        Assert.Equal((30 * 16 + 8, 40 * 16 + 8), world.Actors.CachedPosition(7));
        Assert.Equal((OrderKind.None, PathTable.NoDirection), (world.Orders.Kind(7), world.Paths.Direction(7)));
        Assert.Equal(["prepare", $"moved 7 {30 * 16 + 8} {40 * 16 + 8} 2", "post 0", "refresh"], host.Calls);   // the pixel centre goes to the move event
        Assert.Equal(1, machine.Accumulator);
    }

    [Fact]
    public void TportPlacesTheActorAtTheNearestFreeTileAndFailsWhenNoneIsFree()
    {
        var (_, world, _, _) = Game();
        RegionGrid.SetFlag(world.Map, 30, 40, RegionGrid.Flag40);
        Assert.Equal(1, world.Teleports.Actor(7, 0, 30, 40, 0, 0));
        Assert.Equal((29 * 16 + 8, 39 * 16 + 8), world.Actors.CachedPosition(7));   // x then y: (29, 39) comes first
        for (var x = 0; x < RegionGrid.Width; x++)
        {
            for (var y = 0; y < RegionGrid.Height; y++)
            {
                RegionGrid.SetFlag(world.Map, x, y, RegionGrid.Flag40);
            }
        }
        var before = world.Actors.CachedPosition(7);
        Assert.Equal(0, world.Teleports.Actor(7, 0, 30, 40, 0, 0));
        Assert.Equal(before, world.Actors.CachedPosition(7));
    }

    [Fact]
    public void TportToAnotherRegionTransfersTheActorAndRegion255RemovesIt()
    {
        var (machine, world, host, _) = Game(0, [0x5E, 0x00, 7, 0x00, 5, 0x00, 30, 0x00, 40, 0x00, 0,      // Teleport 7, region 5, 30, 40
                                                0x5E, 0x00, 8, 0x00, 255, 0x00, 1, 0x00, 1, 0x00, 0]);   // Teleport 8, region 255
        host.TransferWorks = false;
        var visible = world.Resolver.Visible;
        visible.Set(0, new VisibleRecord(8 * 16 + 8, 8 * 16 + 8, 0, VisibleObjects.InUse, 8));
        visible.Count = 1;
        world.Actors.SetVisibleIndex(8, 0);
        Run(machine);
        Assert.Equal(["prepare", $"transfer 7 5 {30 * 16 + 8} {40 * 16 + 8}", "refresh", "prepare", "refresh"], host.Calls);
        Assert.Equal(1, machine.Accumulator);                                    // the removal answers 1; the failed transfer answered 0
        Assert.Equal(0, visible.Count);                                          // the actor's visible object and record are gone (ActorRemoval)
        Assert.All(world.Actors.RecordBytes(8).ToArray(), b => Assert.Equal(0xFF, b));
    }

    [Fact]
    public void TportByExternalIdTeleportsEachMatchAndLeavesTheAccumulatorWhenNobodyMatches()
    {
        var (machine, world, _, _) = Game(0, [0x18, 0x00, 77,                                              // accumulator = 77
                                             0x5E, 0x91, 0x00, 190, 0x00, 0, 0x00, 5, 0x00, 5, 0x00, 0]);   // nobody has id -190
        Run(machine);
        Assert.Equal(77, machine.Accumulator);
        Assert.Null(world.Teleport(-190, 0, 5, 5, 0));
        Assert.Equal(1, world.Teleport(-104, 0, 5, 5, 0));
    }

    [Fact]
    public void TheSelectedPartyMemberCentresTheViewAndSkipsTheRefreshAndAFollowerStaysUnlessFollowersArePlaced()
    {
        var (_, world, host, _) = Game();
        world.Registers.SelectedActor = 1;
        world.Teleports.Actor(1, 0, 40, 30, 0, 0);
        Assert.Equal(["prepare", $"moved 1 {40 * 16 + 8} {30 * 16 + 8} 0", "post 0"], host.Calls);
        Assert.Equal((40 * 16 + 8, 30 * 16 + 8), world.Actors.CachedPosition(1));
        host.Calls.Clear();
        var follower = world.Actors.CachedPosition(2);
        world.Teleports.Actor(2, 0, 50, 50, 0, 0);
        Assert.Equal(follower, world.Actors.CachedPosition(2));                 // not selected, and DS:1168 is 0
        Assert.Equal(["prepare", $"moved 2 {50 * 16 + 8} {50 * 16 + 8} 1", "post 0", "refresh"], host.Calls);
        world.PlaceFollowers = true;
        world.Teleports.Actor(2, 0, 50, 50, 0, 0);
        Assert.Equal((50 * 16 + 8, 50 * 16 + 8), world.Actors.CachedPosition(2));
    }

    [Fact]
    public void TheWholePartyIsTeleportedMemberByMemberAndItsOrdersAreCancelled()
    {
        var (machine, world, host, _) = Game(0, [0x5E, 0x7F, 0xFE, 0x00, 0, 0x00, 12, 0x00, 13, 0x00, 0]);   // Teleport 32766 (a word 0x7FFE)
        world.PlaceFollowers = true;
        foreach (var member in Enumerable.Range(0, 4))
        {
            world.Orders.SetOrder(member, 0, 0, 13);
            world.Paths.SetDirection(member, 2);
        }
        Run(machine);
        Assert.Equal(4, host.Calls.Count(call => call.StartsWith("moved", StringComparison.Ordinal)));
        Assert.All(Enumerable.Range(0, 4), member => Assert.Equal((OrderKind.None, PathTable.NoDirection), (world.Orders.Kind(member), world.Paths.Direction(member))));
        Assert.Equal(1, machine.Accumulator);
        host.Calls.Clear();
        world.Teleports.Party(9, 1, 2);                                          // another region: the region service, no per-member work
        Assert.Equal(["region 9 1 2"], host.Calls);
    }
}
