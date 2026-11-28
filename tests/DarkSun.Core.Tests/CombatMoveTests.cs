using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The combat movement: the movement points (sub_63726), the arrival test (sub_2D089), the free-spot search (sub_6C4F2) and the
/// status refresh (sub_839AD). Expectations are worked out by hand from the assembly and the matched C; the original has no captured
/// case for them. The walk itself and the combat animation step are checked on the party save (Host.Tests CombatMoveSaveTests).
/// </summary>
public sealed class CombatMoveTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private sealed class World
    {
        public byte[] Combat { get; } = new byte[80 * CombatStride];
        public byte[] Characters { get; } = new byte[20 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public byte[] Records { get; } = new byte[ActorTable.Capacity * ActorTable.RecordSize];
        public byte[] MapBytes { get; } = new byte[RegionGrid.Cells];
        public GameWorld Game { get; }

        public World()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            var store = new ObjectStore(new ObjectLayout(offsets, new byte[ObjectLayout.FieldCount], [21, CombatStride, 1, CharacterStride, 1]), Catalog,
                [new byte[21], Combat, null, Characters, null]);
            Game = new GameWorld(store, new ActorTable(Records), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Map = new RegionGrid(MapBytes),
                Effects = new ActorEffects(new EffectTable(), new NoEffectServices()),
            };
            for (var handle = 0; handle < 8; handle++)
            {
                Catalog[handle * 3] = (byte)ObjectKind.Combatant;
                BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
                Place(handle, 20 + 3 * handle, 10);
            }
        }

        public void Place(int handle, int tileX, int tileY) => Game.Actors.SetCachedPosition(handle, (ushort)(tileX * 16 + 8), (ushort)(tileY * 16 + 8));
    }

    private sealed class NoEffectServices : IEffectServices
    {
        public int Clock => 0;

        public sbyte ClockDivisor => 1;

        public void ScheduleExpiry(int due, short owner, byte serial) { }

        public void CancelExpiry(short owner, byte serial) { }

        public bool Accepts(short actor, short source, sbyte kind) => true;

        public void BeforeRemove(short actor, short kind) { }

        public void Recalculate(short actor) { }

        public void RewriteTimedOwners(short from, short to) { }
    }

    [Fact]
    public void StraightStepsCostTenAndDiagonalsFourteenAndLowMovesAreZeroed()
    {
        var game = new World().Game;
        var state = game.CombatState;
        state.SetMoves(5, 40);
        state.ActionWords[5] = 3;
        Assert.Equal(3, game.CombatMove.SpendMoves(5, 0));          // 40 - 10
        Assert.Equal(30, state.Moves(5));
        Assert.Equal(3, game.CombatMove.SpendMoves(5, 1));          // 30 - 14
        Assert.Equal(16, state.Moves(5));
        Assert.Equal(2, game.CombatMove.SpendMoves(5, 2));          // 16 - 10 = 6 < 10: zero, moves bit off
        Assert.Equal(0, state.Moves(5));
        Assert.Equal(3, state.StepCount);
        Assert.Equal(5, state.LastStepper);
        game.CombatMove.SpendMoves(6, 4);                           // another actor restarts the count
        Assert.Equal(1, state.StepCount);
        Assert.Equal(6, state.LastStepper);
        Assert.Equal(CombatState.NoActor, state.CycleCursor);
    }

    [Fact]
    public void ExactlyTenLeftIsKeptAfterAFourteenCostStepNowhere()
    {
        var game = new World().Game;
        game.CombatState.SetMoves(5, 24);
        game.CombatState.ActionWords[5] = 1;
        game.CombatMove.SpendMoves(5, 3);                           // 24 - 14 = 10: not below 10, kept
        Assert.Equal(10, game.CombatState.Moves(5));
        Assert.Equal(1, game.CombatState.ActionWords[5]);
    }

    [Fact]
    public void SpendingForAHandleThatIsNotACombatantReturnsEight()
    {
        var world = new World();
        world.Catalog[7 * 3] = (byte)ObjectKind.Item;
        Assert.Equal(8, world.Game.CombatMove.SpendMoves(7, 0));
        Assert.Equal(8, world.Game.CombatMove.SpendMoves(0x270F, 0));
    }

    [Fact]
    public void AnActorOnTheTileOfItsGoToOrderStopsWalking()
    {
        var world = new World();
        var game = world.Game;
        game.Orders.SetOrder(5, 35, 10, OrderKind.Go);
        game.Orders.SetKind(5, 15);
        world.Place(5, 35, 10);
        game.Paths.SetDirection(5, 2);
        game.CombatMove.Arrival.Check(5);
        Assert.Equal(PathTable.NoDirection, game.Paths.Direction(5));
        // one tile off: the route stays
        world.Place(5, 34, 10);
        game.Paths.SetDirection(5, 2);
        game.CombatMove.Arrival.Check(5);
        Assert.Equal(2, game.Paths.Direction(5));
    }

    [Fact]
    public void ReachingTheCreatureItWasSentToClearsTheOrderAndAttacksInCombat()
    {
        var world = new World();
        var game = world.Game;
        var attacks = new List<(int, int, int)>();
        game.CombatMove.Attack = (a, t, d) => attacks.Add((a, t, d));
        game.Orders.SetOrder(5, 6, 0, 19);
        world.Place(5, 40, 20);
        world.Place(6, 41, 20);
        game.Paths.SetDirection(5, 2);
        game.Registers.Mode = 0;
        game.CombatMove.Arrival.Check(5);
        Assert.Empty(attacks);                                       // outside combat: order cleared, no attack
        Assert.Equal(OrderKind.None, game.Orders.Kind(5));
        Assert.Equal(PathTable.NoDirection, game.Paths.Direction(5));

        game.Orders.SetOrder(5, 6, 0, 19);
        game.Paths.SetDirection(5, 2);
        game.Registers.Mode = 2;
        game.CombatMove.Arrival.Check(5);
        Assert.Equal([(5, 6, 1)], attacks);
        Assert.Equal(OrderKind.None, game.Orders.Kind(5));
    }

    [Fact]
    public void TheFreeSpotSearchTakesTheFirstTileWithoutTheOccupiedMarkAndAnswersItsCentre()
    {
        var world = new World();
        var start = world.Game.CombatMove.Start;
        var (x, y) = (30 * 16 + 5, 12 * 16 + 5);
        Assert.True(start.FreeSpotNear(ref x, ref y));
        Assert.Equal((30 * 16 + 8, 12 * 16 + 8), (x, y));            // the tile itself is free

        RegionGrid.SetFlag(world.Game.Map, 30, 12, RegionGrid.Flag40);
        (x, y) = (30 * 16 + 5, 12 * 16 + 5);
        Assert.True(start.FreeSpotNear(ref x, ref y));
        Assert.Equal((29 * 16 + 8, 11 * 16 + 8), (x, y));            // radius 1: column 29 first, row 11 first
    }

    [Fact]
    public void AStatusRefreshWithoutConditionsChangesNothing()
    {
        var world = new World();
        var state = world.Game.CombatState;
        state.ActionWords[3] = 0x27;
        world.Game.CombatMove.Permissions.Refresh(3);
        Assert.Equal(0x27, state.ActionWords[3]);
        state.Initiative[3] = 5;
        world.Game.CombatMove.Permissions.Refresh(3);
        Assert.Equal(5, state.Initiative[3]);
    }
}
