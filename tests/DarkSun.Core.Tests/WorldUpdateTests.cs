using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Time;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The per-frame world update: the timer, the update pass over the order slots (arrival, idle callbacks, rolling cursor and marks,
/// formation), the walk of the active list and the animation stepping, worked out by hand from the original's code (exe 0x1B118,
/// 0x206BD, 0x1C3C4, 0x24F1F, 0x256D9, 0x25A0C, 0x25ADC, 0x1CA61).
/// </summary>
public sealed class WorldUpdateTests
{
    private const int Combatants = 10;
    private const int WalkEast = 9;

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

    /// <summary>An animation whose selectors are the identity: commands 9 to 11 move four pixels east, command 12 ends the step.</summary>
    private sealed class Animations : IResourceSource
    {
        public byte[]? Read(ResourceKind kind, int resource)
        {
            if (kind != ResourceKind.Animation)
            {
                return null;
            }
            var bytes = new byte[AnimationCache.HeaderSize + 40 * 8];
            for (var entry = 0; entry < 36; entry++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(entry * 2), (ushort)entry);
            }
            for (var command = WalkEast; command <= WalkEast + 3; command++)
            {
                var at = AnimationCache.HeaderSize + command * 8;
                bytes[at + 3] = 4;
                bytes[at + 2] = (byte)(command == WalkEast + 3 ? 2 : 0);
            }
            return bytes;
        }
    }

    private sealed class Host : IWorldUpdateHost, IMovementHost
    {
        public List<string> Calls { get; } = [];
        public void PlaySound(byte sound) => Calls.Add($"sound {sound}");
        public void Introduced(int actor) => Calls.Add($"introduced {actor}");
        public void HuntArrived(int tileX, int tileY) => Calls.Add($"hunt {tileX} {tileY}");
        public void Greeted(int actor, int target) => Calls.Add($"greeted {actor} {target}");
        public void Changed(IReadOnlyList<UpdateRect> rectangles) => Calls.Add($"changed {rectangles.Count}");
        public void Moved(int actor, int x, int y, int mode) => Calls.Add($"moved {actor} {x} {y} {mode}");
        public void PrepareTeleport() { }
        public void Refresh() { }
        public void PostPlacement(byte service) { }
        public bool TransferToRegion(int actor, int region, int pixelX, int pixelY) => false;
        public void ChangeRegion(int region, int tileX, int tileY) { }
    }

    /// <summary>
    /// Living combatants 0..9 on tile (handle, handle) at the pixel centre, each with a visible record and the identity animation;
    /// open ground; mode 0 (exploring); order slots as in the order tests.
    /// </summary>
    private static (WorldUpdate Update, GameWorld World, Host Host, ScriptMachine Machine, byte[] Combat) Game(params byte[][] chunks)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var combat = new byte[Combatants * 58];
        for (var handle = 0; handle < Combatants; handle++)
        {
            catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)handle);
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(handle * 58 + 6), (short)(-100 - handle));
            combat[handle * 58 + 28] = 1;
            BinaryPrimitives.WriteInt16LittleEndian(combat.AsSpan(handle * 58), 10);
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, combat, null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var visible = new VisibleObjects();
        for (var handle = 0; handle < Combatants; handle++)
        {
            actors.SetCachedPosition(handle, (ushort)(handle * 16 + 8), (ushort)(handle * 16 + 8));
            actors.SetVisibleIndex(handle, (short)handle);
            visible.Set(handle, new VisibleRecord((ushort)(handle * 16 + 8), (ushort)(handle * 16 + 8), 0, VisibleObjects.InUse, (short)handle));
            actors.SetBitmapSlot(handle, -1);
        }
        visible.Count = Combatants;
        var registers = new WorldRegisters();
        var freeLists = new CatalogFreeLists(store);
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), freeLists, visible, registers, NoEffectReferences.Instance);
        var host = new Host();
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
            MovementHost = host,
        };
        var cache = new AnimationCache(new Animations(), world.Engine.Animations);
        var slot = cache.Acquire(1);
        for (var handle = 0; handle < Combatants; handle++)
        {
            actors.SetAnimation(handle, slot);
        }
        var machine = new ScriptMachine(new Library(chunks), new ScriptHost(registers, store, new NoText(), world, () => 0));
        var update = new WorldUpdate(world, new ScriptEvents(machine, world)) { Host = host };
        world.Engine.Input.UpdateMode = 1;
        return (update, world, host, machine, combat);
    }

    private static (int X, int Y) Tile(GameWorld world, int actor) => (world.Actors.CachedPosition(actor).X >> 4, world.Actors.CachedPosition(actor).Y >> 4);

    [Fact]
    public void TheTimerAdvancesTheClockPalettesEvery8thTickAndTheGameTimeEvery64thWhenExploring()
    {
        var (update, world, _, _, _) = Game();
        for (var tick = 1; tick <= 63; tick++)
        {
            update.Tick();
        }
        Assert.Equal((63u, 0), (world.Engine.Animations.Clock, world.Registers.Time));
        Assert.True(update.PaletteDue);
        update.Tick();
        Assert.Equal(1, world.Registers.Time);
        world.Registers.Mode = 2;
        for (var tick = 0; tick < 64; tick++)
        {
            update.Tick();
        }
        Assert.Equal(1, world.Registers.Time);
        Assert.True(update.Stepping.TickPending);
    }

    [Fact]
    public void TheTimerCallbackSetsThePendingFlagAndTheGameTimeNeedsTheModeAndSceneConditions()
    {
        var (update, world, _, _, _) = Game();
        update.TickPending = false;
        update.Tick();
        Assert.True(update.TickPending);
        Assert.False(update.PaletteDue);
        // exe 0x25D18: the game time (name 0x29) advances on every 64th tick only when DS:11B8 == 1, name 0x20 == 0 and DS:0BC9 != 2
        world.Engine.Animations.Clock = 63;
        world.Engine.Input.UpdateMode = 5;
        update.Tick();
        Assert.Equal(0, world.Registers.Time);
        world.Engine.Animations.Clock = 127;
        world.Engine.Input.UpdateMode = 1;
        update.SceneMode = 2;
        update.Tick();
        Assert.Equal(0, world.Registers.Time);
        world.Engine.Animations.Clock = 191;
        update.SceneMode = 0;
        update.Tick();
        Assert.Equal(1, world.Registers.Time);
        world.Engine.Animations.Clock = uint.MaxValue;
        update.Tick();
        Assert.Equal(0u, world.Engine.Animations.Clock);
        Assert.True(update.PaletteDue);
    }

    [Fact]
    public void AFrameInInputModeOneRunsTheTimedEventsDueNowAndOtherModesLeaveThem()
    {
        // exe 0x1CA61: input mode 1 calls the timed event dispatch 2267:0348 after the active-actor update; an event due now is taken out
        var (update, world, _, _, _) = Game();
        world.Registers.Time = 40;
        var queue = world.Time.Queue;
        queue.Insert(0, 40, 9, new byte[TimedEventQueue.PayloadSize]);
        queue.Insert(0, 41, 9, new byte[TimedEventQueue.PayloadSize]);
        world.Engine.Input.UpdateMode = 5;
        update.Frame();
        Assert.Equal(2, queue.Count(0));
        world.Engine.Input.UpdateMode = 1;
        update.Frame();
        Assert.Equal(1, queue.Count(0));
        Assert.Equal(41, queue.Due(0, 0));
    }

    [Fact]
    public void AnActorWithAGoxyOrderWalksItsRouteOneCommandPerFrameAndTheMoveEventsFireOnTheWay()
    {
        var (update, world, host, _, _) = Game();
        world.IssueOrder(5, OrderKind.Coordinate, 8, 5);
        Assert.Equal(2, world.Paths.Direction(5));
        var frames = 0;
        for (; frames < 200 && Tile(world, 5) != (8, 5); frames++)
        {
            update.Tick();
            update.Frame();
        }
        Assert.Equal((8, 5), Tile(world, 5));
        // three tiles of sixteen pixels in four-pixel commands, one per frame: the actor starts on a tile's middle, so ten commands
        Assert.InRange(frames, 9, 12);
        Assert.Contains("moved 5 6 5 2", host.Calls);
        Assert.Contains("moved 5 7 5 2", host.Calls);
        Assert.Contains("introduced 5", host.Calls);
        // the footprint followed: the old tile is free, the new one occupied
        Assert.Equal(0, RegionGrid.GetFlag40(world.Map, 5, 5));
    }

    [Fact]
    public void NothingStepsBetweenTwoTicks()
    {
        var (update, world, _, _, _) = Game();
        world.IssueOrder(5, OrderKind.Coordinate, 8, 5);
        update.Tick();
        update.Frame();
        var after = world.Actors.CachedPosition(5);
        update.Frame();
        update.Frame();
        Assert.Equal(after, world.Actors.CachedPosition(5));
        update.Tick();
        update.Frame();
        Assert.NotEqual(after, world.Actors.CachedPosition(5));
    }

    [Fact]
    public void AGoOrderEndsWhenTheActorIsNextToItsTargetAndAFarOneKeepsItsRoute()
    {
        var (update, world, _, _, _) = Game();
        world.Orders.Issue(5, OrderKind.Go, 6, 0);
        update.Pass.Run(5);
        Assert.Equal((OrderKind.None, PathTable.NoDirection), (world.Orders.Kind(5), world.Paths.Direction(5)));
        world.Orders.Issue(2, OrderKind.Go, 8, 0);
        world.Paths.SetDirection(2, 3);
        update.Pass.Run(2);
        Assert.Equal(OrderKind.Go, world.Orders.Kind(2));
    }

    [Fact]
    public void AGoxyOrderOnItsTileIsClearedAndAHuntAtItsTargetCallsTheHost()
    {
        var (update, world, host, _, _) = Game();
        world.Orders.Issue(4, OrderKind.Coordinate, 4, 4);
        update.Pass.Run(4);
        Assert.Equal(OrderKind.None, world.Orders.Kind(4));
        world.Orders.Issue(2, OrderKind.Hunt, 3, 0);
        update.Pass.Run(2);
        Assert.Contains("hunt 2 2", host.Calls);
        Assert.Equal(OrderKind.None, world.Orders.Kind(2));
    }

    // orig: sub_2B2BD exe 0x20A35: a hunter's fresh plan reads its far distance from the stack word sub_2CC45 left: the hunter's tile row.
    // A row above 24 notes the far plan, and a second far hunter waits (its kind negated) until 32 ticks have passed (recorded-session stage 5)
    [Theory]
    [InlineData(40, true)]
    [InlineData(10, false)]
    public void AHunterOnARowAbove24MakesTheNextFarHunterWait(int row, bool waits)
    {
        var (update, world, _, _, _) = Game();
        world.PathService.LastFarPlan = uint.MaxValue - 100;     // the last far plan was 100 ticks ago
        foreach (var hunter in new[] { 5, 6 })
        {
            world.Actors.SetCachedPosition(hunter, (ushort)((40 + hunter) * 16 + 8), (ushort)((row + hunter - 5) * 16 + 8));
            world.Paths.SetDirection(hunter, PathTable.NoDirection);
            world.Orders.Issue(hunter, OrderKind.Hunt, 0, 0);
        }
        update.Pass.Run(5);
        Assert.Equal(OrderKind.Hunt, world.Orders.Kind(5));
        update.Pass.Run(6);
        Assert.Equal((short)(waits ? -OrderKind.Hunt : OrderKind.Hunt), world.Orders.Kind(6));
    }

    [Fact]
    public void TheUpdatePassRunsTheIdleScriptOfAnActorWithoutOrders()
    {
        var (update, world, _, machine, _) = Game([0x16, 0x00, 0x07, 0x87, 0x01]);   // word 1 = 7
        world.Orders.WriteScript(6, OrderScriptMode.Idle, 0, 1, 0, 0);
        update.Pass.Run(6);
        Assert.Equal(7, update.Pass.Cursor);
        Assert.Equal(7, machine.Variables.GlobalWords[1]);
        Assert.Equal(6, world.Registers.EventActor);
        // an explicit update marks the actor; the rolling pass skips it once and unmarks it
        machine.Variables.GlobalWords[1] = 0;
        Assert.NotEqual(0, world.Orders.Flags(6) & OrderTable.ProcessingMark);
        update.Pass.Cursor = 0;
        update.Pass.Run(ActorUpdatePass.Rolling);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
        Assert.Equal(0, world.Orders.Flags(6) & OrderTable.ProcessingMark);
        update.Pass.Cursor = 0;
        update.Pass.Run(ActorUpdatePass.Rolling);
        Assert.Equal(7, machine.Variables.GlobalWords[1]);
        Assert.Equal(0, update.Pass.Cursor);
    }

    [Fact]
    public void TheRollingScanStopsAtItsBudgetAndKeepsItsCursor()
    {
        var (update, world, _, machine, _) = Game([0x16, 0x00, 0x07, 0x87, 0x01]);
        world.Orders.WriteScript(8, OrderScriptMode.Idle, 0, 1, 0, 0);
        // a script that takes the clock past the budget is not modelled; here the clock moves between the calls only
        update.Pass.Cursor = 9;
        update.Pass.Run(ActorUpdatePass.Rolling);
        Assert.Equal(0, machine.Variables.GlobalWords[1]);
        Assert.Equal(0, update.Pass.Cursor);
    }

    [Fact]
    public void TheFollowersTakeTheirPlacesNextToTheSelectedPartyMember()
    {
        var (update, world, _, _, _) = Game();
        world.Registers.SelectedActor = 0;
        world.Paths.SetDirection(0, PathTable.NoDirection);      // the leader stands still
        world.Actors.SetCachedPosition(1, 4 * 16 + 8, 4 * 16 + 8);
        update.Pass.Run(ActorUpdatePass.Rolling);
        // the first follower stands south-east (formation direction 3) of the leader's tile (0, 0)
        Assert.Equal((OrderKind.Coordinate, 1, 1), (world.Orders.Kind(1), world.Orders.Target(1), BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(1)[2..])));
    }

    // orig: update_orders: when the game time went back by more than 60 (3972:0002 less the time), each follower that reaches the formation step gets
    // sub_2CDEE: the prepared mark (bit 1) of its upkeep powers is cleared
    [Fact]
    public void ATimeStepBackClearsTheFollowersUpkeepPowerMarks()
    {
        var (update, world, _, _, _) = Game();
        var executable = new byte[300000];
        executable[282512 + 2 + 8 * 4] = 1;                      // power 4 costs upkeep
        world.CombatAi.Tables = AiTables.FromExecutable(executable);
        world.Registers.SelectedActor = 0;
        world.Paths.SetDirection(0, PathTable.NoDirection);
        world.Actors.SetCachedPosition(1, 4 * 16 + 8, 4 * 16 + 8);
        Array.Fill(world.CombatState.PowerFlags, (byte)0xFF);
        world.Registers.Time = 100;
        update.Pass.LastSync = 500;
        update.Pass.Run(ActorUpdatePass.Rolling);
        Assert.Equal(100, update.Pass.LastSync);
        Assert.Equal(0xFD, world.CombatState.PowerFlags[1 * 0x22 + 4]);
        Assert.Equal(0xFF, world.CombatState.PowerFlags[0 * 0x22 + 4]);    // the selected member is skipped
    }

    [Fact]
    public void AnActorBitmapIsLoadedIntoASlotWithItsFrameSizeAndAMissingOneGetsNone()
    {
        var (_, world, _, _, _) = Game();
        world.BitmapSizes = new FixedSizes();
        BinaryPrimitives.WriteUInt16LittleEndian(world.Actors.RecordBytes(3)[24..], 7);
        world.Bitmaps.Prepare(3, true, 0);
        Assert.NotEqual(-1, world.Actors.BitmapSlot(3));
        Assert.Equal(((sbyte)20, (sbyte)30), world.Actors.BitmapSize(3));
        world.Bitmaps.Prepare(3, false, 1);      // bitmap 8 does not exist
        Assert.Equal(-1, world.Actors.BitmapSlot(3));
    }

    [Fact]
    public void ThePumpRunsTheAnimationPassOncePerCountAndNoneForACountOfZeroOrLess()
    {
        var (update, _, _, _, _) = Game();
        update.TickPending = true;
        update.PumpAnimation(0);
        update.PumpAnimation(-2);
        Assert.True(update.TickPending);          // no pass ran
        update.PumpAnimation(1);
        Assert.False(update.TickPending);         // a pass consumed the tick
    }

    [Fact]
    public async Task WaitingRunsPassesUntilTheActorsPendingBitIsClearAndNoneForNoCycles()
    {
        var (update, world, _, _, _) = Game();
        world.Engine.Animations.SetCommand(3, 12);
        Assert.NotEqual(0, world.Actors.Flags(3) & 1);
        update.TickPending = true;
        update.WaitAnimation(3, 0);
        Assert.NotEqual(0, world.Actors.Flags(3) & 1);          // no cycles, no pass
        Assert.True(update.TickPending);
        // the pass runs on a thread the test can give up on: an actor whose bit never clears would keep the original in its loop as well
        var waiting = Task.Run(() => update.WaitAnimation(3, 1));
        Assert.Same(waiting, await Task.WhenAny(waiting, Task.Delay(5000)));
        Assert.Equal(0, world.Actors.Flags(3) & 1);
        Assert.False(update.TickPending);                       // a pass ran
    }

    [Fact]
    public void WaitingForAnActorWithNothingPendingStillRunsAPassFirst()
    {
        var (update, world, _, _, _) = Game();
        update.TickPending = true;
        Assert.Equal(0, world.Actors.Flags(5) & 1);
        update.WaitAnimation(5, 1);
        Assert.False(update.TickPending);                       // the test is after the pass: one pass, then the bit is seen clear
    }

    private sealed class FixedSizes : IBitmapSizes
    {
        public int? FrameCount(int bitmap) => bitmap == 7 ? 2 : null;

        public (int Width, int Height)? FrameSize(int bitmap, int frame) => bitmap == 7 && frame < 2 ? (20, 30) : null;
    }
}
