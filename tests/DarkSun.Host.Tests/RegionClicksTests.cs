using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;

namespace DarkSun.Host.Tests;

/// <summary>
/// What a click in the region view makes the world do, and the host's movement services: worked out from the original's click
/// handler (sub_25F48 exe 0x1B348, sub_25C97 exe 0x1B097, sub_2587A exe 0x1AC7A), on a small world of ten combatants in open ground.
/// </summary>
public sealed class RegionClicksTests
{
    private const int Outsider = 60;
    private const int Creature = 7;
    private const int Marker = 9;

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

    private sealed class Switch : IRegionSwitch
    {
        public List<string> Calls { get; } = [];
        public bool Works { get; set; } = true;

        public bool Enter(int region, int tileX, int tileY)
        {
            Calls.Add($"enter {region} {tileX} {tileY}");
            return Works;
        }
    }

    private sealed record Game(GameWorld World, ScriptEvents Events, RegionClicks Clicks, RegionMovementHost Host, Switch Regions, List<string> Log)
    {
        public int? HitAt { get; set; }
    }

    /// <summary>
    /// Combatants 0..9 (external id -(100 + handle)) and an outsider at 60, each standing on tile (handle, handle) at the pixel centre;
    /// actor 1 is selected and the mode is exploration. Chunk 1 (Wait actor 9) is what a trigger runs, so a fired trigger shows as
    /// actor 9's order kind.
    /// </summary>
    private static Game Build(bool combat = false)
    {
        var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
        offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = 29;
        var types = new byte[ObjectLayout.FieldCount];
        types[72] = 0x12;
        types[74] = 0x11;
        var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        var records = new byte[11 * 58];
        foreach (var handle in Enumerable.Range(0, 10).Append(Outsider))
        {
            var record = handle == Outsider ? 10 : handle;
            catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(catalog.AsSpan(handle * 3 + 1), (short)record);
            BinaryPrimitives.WriteInt16LittleEndian(records.AsSpan(record * 58 + 6), (short)(-100 - handle));
        }
        var store = new ObjectStore(new ObjectLayout(offsets, types, [1, 58, 1, 71, 1]), catalog, [null, records, null, new byte[71], null]);
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        foreach (var handle in Enumerable.Range(0, 10).Append(Outsider))
        {
            actors.SetCachedPosition(handle, (ushort)(handle * 16 + 8), (ushort)(handle * 16 + 8));
        }
        var registers = new WorldRegisters { Mode = (short)(combat ? 2 : 0), SelectedActor = 1 };
        var freeLists = new CatalogFreeLists(store);
        foreach (var free in new[] { 21, 20 })
        {
            freeLists.Push(free, CatalogList.OrderSlots);
        }
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), freeLists, new VisibleObjects(), registers, NoEffectReferences.Instance);
        var world = new GameWorld(store, actors, registers, new TriggerTable(8), new LoggedScriptWorld(_ => { }), resolver)
        {
            Map = new RegionGrid(new byte[RegionGrid.Cells]),
        };
        var machine = new ScriptMachine(new Library([0x62, 0x00, Marker]), new ScriptHost(registers, store, new NoText(), world, () => 0));
        var events = new ScriptEvents(machine, world);
        Game? game = null;
        var clicks = new RegionClicks(world, events, (vx, vy, sx, sy) => game!.HitAt);
        var regions = new Switch();
        var log = new List<string>();
        var host = new RegionMovementHost(() => events, () => regions, log.Add);
        world.MovementHost = host;
        if (combat)
        {
            // a fight in progress with no player turn open (the turn word holds its none value once combat has set it)
            world.CombatState.TurnActor = DarkSun.Core.World.Combat.CombatState.NoActor;
        }
        return game = new Game(world, events, clicks, host, regions, log);
    }

    private static short Second(GameWorld world, int slot) => BinaryPrimitives.ReadInt16LittleEndian(world.Orders.Record(slot)[2..]);

    [Fact]
    public void AClickOnGroundGivesTheSelectedMemberAGoToTileOrderAndPlansTheRoute()
    {
        var game = Build();
        game.World.Engine.View.X = 16;
        game.World.Engine.View.Y = 32;
        Assert.Equal(WalkResult.ToTile, game.Clicks.Walk(100, 50));     // screen (100, 50) + view (16, 32) = pixel (116, 82): tile (7, 5)
        var orders = game.World.Orders;
        Assert.Equal((7, 5, OrderKind.Coordinate), (orders.Target(1), Second(game.World, 1), orders.Kind(1)));
        Assert.NotEqual(PathTable.NoDirection, game.World.Paths.Direction(1));
        Assert.Equal(OrderKind.None, orders.Kind(2));
    }

    [Fact]
    public void AClickOnABlockedTileDoesNothing()
    {
        var game = Build();
        RegionGrid.SetFlag(game.World.Map!, 10, 6, RegionGrid.Flag40);
        Assert.Equal(WalkResult.Ignored, game.Clicks.Walk(160, 100));  // tile (10, 6)
        Assert.Equal(OrderKind.None, game.World.Orders.Kind(1));
    }

    [Fact]
    public void AClickOnACreatureOrdersTheMemberToWalkUpToItAtItsHandle()
    {
        var game = Build();
        game.HitAt = Creature;
        Assert.Equal(WalkResult.ToCreature, game.Clicks.Walk(10, 10));
        Assert.Equal((Creature, 19), ((int)game.World.Orders.Target(1), (int)game.World.Orders.Kind(1)));
    }

    [Fact]
    public void ACreatureOnABlockedTileIsStillTheTarget()
    {
        var game = Build();
        RegionGrid.SetFlag(game.World.Map!, 0, 0, RegionGrid.Flag40);
        game.HitAt = Creature;
        Assert.Equal(WalkResult.ToCreature, game.Clicks.Walk(8, 8));
    }

    [Fact]
    public void AHitOnAPartyMemberIsNotATargetAndTheTileIsUsed()
    {
        var game = Build();
        game.HitAt = 3;
        Assert.Equal(WalkResult.ToTile, game.Clicks.Walk(160, 100));
    }

    [Fact]
    public void ACombatClickIsNotHandled()
    {
        var game = Build(combat: true);
        Assert.Equal(WalkResult.Ignored, game.Clicks.Walk(160, 100));
        Assert.Equal(OrderKind.None, game.World.Orders.Kind(1));
    }

    [Fact]
    public void WithNoPartyMemberSelectedNothingMoves()
    {
        var game = Build();
        game.World.Registers.SelectedActor = Creature;
        Assert.Equal(-1, game.Clicks.Controlled);
        Assert.Equal(WalkResult.Ignored, game.Clicks.Walk(160, 100));
    }

    [Fact]
    public void AClickCentersTheViewOnAMemberThatIsOutsideIt()
    {
        var game = Build();
        game.World.Actors.SetCachedPosition(1, 1000, 700);
        game.World.Engine.View.X = 0;
        game.World.Engine.View.Y = 0;
        game.Clicks.Walk(160, 100);
        // orig: sub_293EF snaps the corner to 8 pixels: 1000 - 160 = 840, 700 - 100 = 600
        Assert.Equal((840, 600), ((int)game.World.Engine.View.X, (int)game.World.Engine.View.Y));
    }

    [Fact]
    public void AMemberInsideTheViewLeavesItWhereItIs()
    {
        var game = Build();
        game.World.Engine.View.X = 0;
        game.World.Engine.View.Y = 0;
        game.World.Actors.SetCachedPosition(1, 100, 100);
        game.Clicks.Walk(160, 100);
        Assert.Equal((0, 0), ((int)game.World.Engine.View.X, (int)game.World.Engine.View.Y));
    }

    [Fact]
    public void ActionsAreTheTriggerListsThatHoldAScriptForTheObjectsId()
    {
        var game = Build();
        var id = (short)game.World.Objects.ReadField(Creature, 72);
        Assert.Empty(game.Clicks.Actions(Creature));
        game.World.RegisterTrigger(TriggerList.Look, new TriggerRegistration(0, 1, id, 0, 0, 0, 0, false));
        game.World.RegisterTrigger(TriggerList.Talk, new TriggerRegistration(0, 1, id, 0, 0, 0, 0, false));
        Assert.Equal(["Talk", "Look"], game.Clicks.Actions(Creature).Select(a => a.Name));
        Assert.Empty(game.Clicks.Actions(1));       // an object is not an action on itself
    }

    [Fact]
    public void ChoosingAnActionRunsItsScriptWithTheMemberAndTheObjectNamed()
    {
        var game = Build();
        var id = (short)game.World.Objects.ReadField(Creature, 72);
        game.World.RegisterTrigger(TriggerList.Talk, new TriggerRegistration(0, 1, id, 0, 0, 0, 0, false));
        Assert.True(game.Clicks.Actions(Creature)[0].Perform());
        Assert.Equal(OrderKind.Wait, game.World.Orders.Kind(Marker));
        Assert.Equal((1, Creature), ((int)game.World.Registers.EventActor, (int)game.World.Registers.Target));
    }

    [Fact]
    public void TheMoveEventReachesTheTileTriggerWithItsPriority()
    {
        var game = Build();
        game.World.RegisterTrigger(TriggerList.MoveBox, new TriggerRegistration(0, 1, 3, 4, 1, 1, 1, false));
        game.Host.Moved(2, 3, 4, 2);                 // the box accepts priorities up to its 1 (a tile node keeps its own priority byte, C: TriggerTable.InsertTile)
        Assert.Equal(OrderKind.None, game.World.Orders.Kind(Marker));
        game.Host.Moved(2, 3, 4, 1);
        Assert.Equal(OrderKind.Wait, game.World.Orders.Kind(Marker));
    }

    [Fact]
    public void ARegionChangeGoesToTheSwitchAndAFailureIsLogged()
    {
        var game = Build();
        game.Host.ChangeRegion(5, 12, 13);
        Assert.Equal(["enter 5 12 13"], game.Regions.Calls);
        Assert.Empty(game.Log);
        game.Regions.Works = false;
        game.Host.ChangeRegion(6, 1, 2);
        Assert.Single(game.Log);
        Assert.False(game.Host.TransferToRegion(2, 5, 8, 8));
        Assert.Equal(2, game.Log.Count);
    }

    // orig: the view control's handler exe 0x1BCC3, its word 8 (the pointer moving, 1587:1087): sub_2826A and sub_6C103 only with the scene running (DS:0BC9 1), an input mode
    // other than 3 and 5, and outside combat or with DS:4979 below 4. GitHub issue #14: an item picked from a corpse's six cells (the scene suspended by sub_6529C, the mode
    // saved and 0) turned back into the arrow over the scene; the original leaves the item's cursor
    [Fact]
    public void ThePointerOverTheSceneChoosesACursorOnlyWhileTheSceneRunsAndNoItemOrTargetIsInHand()
    {
        var game = Build();
        var world = game.World;
        var input = world.Engine.Input;
        world.SceneMode = SceneModes.Running;
        input.UpdateMode = 2;
        Assert.Equal(HoverCursor.LookNothing, game.Clicks.PointerAt(100, 50));

        // the six-cell container open: the scene suspended and the mode saved as 0
        world.SceneMode = SceneModes.Suspended;
        input.UpdateMode = 0;
        Assert.Equal(-1, game.Clicks.PointerAt(100, 50));

        world.SceneMode = SceneModes.Running;
        input.UpdateMode = 3;
        Assert.Equal(-1, game.Clicks.PointerAt(100, 50));
        input.UpdateMode = 5;
        Assert.Equal(-1, game.Clicks.PointerAt(100, 50));

        // in combat the active actor must be a party member
        input.UpdateMode = 2;
        world.Registers.Mode = 2;
        input.CursorSource = 9;
        Assert.Equal(-1, game.Clicks.PointerAt(100, 50));
        input.CursorSource = 1;
        Assert.Equal(HoverCursor.LookNothing, game.Clicks.PointerAt(100, 50));
    }

    // orig: the view control's word 0x40 (CombatCommands.ViewPress): sub_25F48 only with the scene running (DS:0BC9 1); GitHub issue #14
    [Fact]
    public void ALeftPressIsAClickOfTheInputModeOnlyWhileTheSceneRuns()
    {
        var game = Build();
        game.World.Engine.View.X = 16;
        game.World.Engine.View.Y = 32;
        game.World.SceneMode = SceneModes.Suspended;
        Assert.Equal("no click now", game.Clicks.Click(100, 50, false, SceneModes.Suspended));
        Assert.Equal(OrderKind.None, game.World.Orders.Kind(1));

        game.World.SceneMode = SceneModes.Running;
        Assert.Equal(nameof(WalkResult.ToTile), game.Clicks.Click(100, 50, false, SceneModes.Running));
        Assert.Equal(OrderKind.Coordinate, game.World.Orders.Kind(1));
    }

    [Fact]
    public void TheClockRunsAtNinetySixTicksPerSecond()
    {
        Assert.Equal((0u, 96u, 144u), (GameSession.Ticks(0), GameSession.Ticks(1000), GameSession.Ticks(1500)));
    }
}
