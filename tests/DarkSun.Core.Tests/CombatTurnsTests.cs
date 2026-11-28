using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Tests;

/// <summary>
/// The turn machine: the status word, delaying, the new round's initiative, picking the next actor, the state machine's modes and the
/// saved orders. Expectations are worked out by hand from the matched C and the assembly of sub_636D2, sub_63876, sub_637F4, sub_61A34,
/// sub_61C96 and sub_61787 (the original has no captured case for them).
/// </summary>
public sealed class CombatTurnsTests
{
    private const int CombatStride = 58;
    private const int CharacterStride = 71;

    private sealed class Fixture
    {
        public byte[] Combat { get; } = new byte[60 * CombatStride];
        public byte[] Characters { get; } = new byte[20 * CharacterStride];
        public byte[] Catalog { get; } = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
        public GameWorld Game { get; }

        public Fixture()
        {
            var offsets = Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray();
            offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 72] = 6;
            offsets[((int)ObjectKind.Combatant - 1) * ObjectLayout.FieldCount + 74] = 29;
            var types = new byte[ObjectLayout.FieldCount];
            types[72] = 0x12;
            types[74] = 0x10;
            var store = new ObjectStore(new ObjectLayout(offsets, types, [21, CombatStride, 1, CharacterStride, 1]), Catalog,
                [new byte[21], Combat, null, Characters, null]);
            Game = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(),
                new TriggerTable(8), new LoggedScriptWorld(_ => { }))
            {
                Map = new RegionGrid(new byte[RegionGrid.Cells]),
                Effects = new ActorEffects(new EffectTable(), UnportedEffectServices.Instance),
            };
            for (var member = 0; member < 4; member++)
            {
                Add(member, 1, 30 + member, 10);
            }
            for (var handle = 5; handle < 8; handle++)
            {
                Add(handle, 2, 30 + handle, 14);
            }
            Game.Registers.SelectedActor = 0;
        }

        public void Add(int handle, int allegiance, int tileX, int tileY)
        {
            Catalog[handle * 3] = (byte)ObjectKind.Combatant;
            BinaryPrimitives.WriteInt16LittleEndian(Catalog.AsSpan(handle * 3 + 1), (short)handle);
            Combat[handle * CombatStride + 29] = (byte)allegiance;
            Combat[handle * CombatStride + 28] = 1;
            Combat[handle * CombatStride + 27] = 9;
            BinaryPrimitives.WriteInt16LittleEndian(Combat.AsSpan(handle * CombatStride), 10);
            Game.Actors.SetCachedPosition(handle, (ushort)(tileX * 16 + 8), (ushort)(tileY * 16 + 8));
        }
    }

    [Fact]
    public void TheStatusWordIsZeroWithoutInitiativeAndAccumulatesBits()
    {
        var f = new Fixture();
        var state = f.Game.CombatState;
        // the table is zero before the first combat start; a turn without initiative holds -1
        state.Initiative[5] = CombatState.NoInitiative;
        state.ActionWords[5] = 0x3FF;
        Assert.Equal(0, state.Actions(5));
        state.Initiative[5] = 12;
        Assert.Equal(0x3FF, state.Actions(5));
        state.ActionWords[5] = 1;
        state.GrantActions(5, 0x10);
        Assert.Equal(0x11, state.Actions(5));
        state.GrantActions(5, 0);
        Assert.Equal(0, state.Actions(5));
        Assert.Equal(CombatState.NoInitiative, state.Initiative[5]);
        Assert.Equal(0, state.ActionWords[5]);
        Assert.Equal(0, state.Actions(200));
    }

    [Fact]
    public void DelayCapsOrLowersInitiativeAndWaitEndsTheTurn()
    {
        var f = new Fixture();
        var state = f.Game.CombatState;
        var order = f.Game.Flow.Order;
        state.Initiative[6] = 27;
        order.Delay(6, 2);
        Assert.Equal(10, state.Initiative[6]);
        Assert.Equal(CombatState.TurnDone, state.ActionWords[6]);
        order.Delay(6, 2);
        Assert.Equal(9, state.Initiative[6]);
        state.Initiative[6] = 1;
        order.Delay(6, 2);
        Assert.Equal(1, state.Initiative[6]);
        order.Delay(6, 1);
        Assert.Equal(1, state.Waiting[6]);
        Assert.Equal(CombatState.NoInitiative, state.Initiative[6]);
    }

    [Fact]
    public void ANewRoundRollsInitiativeAndMovesOnlyForTheCombatantsThatFight()
    {
        var f = new Fixture();
        var state = f.Game.CombatState;
        f.Game.Random.State = 12345;
        f.Combat[7 * CombatStride + 28] = 3;      // handle 7 is down
        var expected = new BorlandRandom { State = 12345 };
        var order = f.Game.Flow.Order;
        order.Clear();
        Assert.True(state.FirstRound);
        var timeBefore = f.Game.Registers.Time;
        Assert.True(order.NewRound());
        Assert.False(state.FirstRound);
        Assert.Equal(timeBefore, f.Game.Registers.Time);
        foreach (var handle in new[] { 0, 1, 2, 3, 5, 6 })
        {
            var roll = (int)((long)expected.Next() * 10 / 0x8000);
            var tie = (int)((long)expected.Next() * 200 / 0x8000);
            Assert.Equal(roll + CombatStats.DexterityReaction(f.Game.Objects, handle) + 20, state.Initiative[handle]);
            Assert.Equal(tie, state.TieBreak[handle]);
            Assert.Equal(90, state.Moves(handle));
            Assert.Equal(0x3FF, state.ActionWords[handle]);
        }
        Assert.Equal(CombatState.NoInitiative, state.Initiative[7]);
        Assert.Equal(0, state.Moves(7));
        Assert.Equal(CombatState.NoActor, state.CycleCursor);
        Assert.True(order.NewRound());
        Assert.Equal(timeBefore + 0x3C, f.Game.Registers.Time);
        Assert.Equal(1, state.RoundClock);
    }

    [Fact]
    public void ACreatureBeyondTwentyFourTilesFromTheParty_DoesNotFight()
    {
        var f = new Fixture();
        f.Add(8, 2, 100, 60);
        var order = f.Game.Flow.Order;
        order.Clear();
        order.NewRound();
        Assert.Equal(CombatState.NoInitiative, f.Game.CombatState.Initiative[8]);
        Assert.NotEqual(CombatState.NoInitiative, f.Game.CombatState.Initiative[5]);
    }

    [Fact]
    public void ThePickIsTheHighestInitiativeThenTheHighestTieBreakAndItsTurnIsPrepared()
    {
        var f = new Fixture();
        var state = f.Game.CombatState;
        var order = f.Game.Flow.Order;
        foreach (var (handle, initiative, tie) in new[] { (0, 21, 5), (1, 25, 10), (2, 25, 90), (5, 22, 100), (6, 24, 1) })
        {
            state.Initiative[handle] = (short)initiative;
            state.TieBreak[handle] = (short)tie;
            state.ActionWords[handle] = 0x3FF | CombatState.TurnDone;
        }
        f.Game.Orders.SetKind(2, 19);
        f.Game.Paths.SetDirection(2, 3);
        state.Waiting[2] = 1;
        var pool = -1;
        Assert.Equal(2, order.PickNext(ref pool));
        Assert.Equal(2, pool);
        Assert.Equal(0, f.Game.Orders.Kind(2));
        Assert.Equal(PathTable.NoDirection, f.Game.Paths.Direction(2));
        Assert.Equal(0, state.Waiting[2]);
        Assert.Equal(0, state.ActionWords[2] & CombatState.TurnDone);
        state.Initiative[2] = CombatState.NoInitiative;
        Assert.Equal(1, order.PickNext(ref pool));
    }

    [Fact]
    public void TheStateMachineStartsCombatPicksPlayersAndAiAndEndsWhenOneSideIsOut()
    {
        var f = new Fixture();
        var state = f.Game.CombatState;
        var flow = f.Game.Flow;
        f.Game.Registers.Mode = 1;
        var ai = new List<int>();
        flow.Links.AiTurn = actor =>
        {
            ai.Add(actor);
            state.GrantActions(actor, 0);
            return 2;
        };
        for (var handle = 5; handle < 8; handle++)
        {
            f.Combat[handle * CombatStride + 33] = 0x20;     // AI controlled
        }
        var active = CombatState.NoActor;
        Assert.Equal(2, flow.Step(1, ref active));           // the start picks the first actor of the first round
        var first = active;
        Assert.InRange(first, 0, 7);
        // every following mode 2 call consumes the turn and picks the next one, in descending initiative order
        var seen = new List<int> { first };
        for (var turn = 0; turn < 5; turn++)
        {
            var before = active;
            var result = flow.Step(2, ref active);
            Assert.Equal(2, result);
            Assert.NotEqual(before, active);
            seen.Add(active);
        }
        Assert.Equal(6, seen.Count);
        Assert.All(seen.Distinct(), h => Assert.InRange(h, 0, 7));
        Assert.All(ai, h => Assert.InRange(h, 5, 7));
        // the hostile side goes down: the next call ends combat
        for (var handle = 5; handle < 8; handle++)
        {
            f.Combat[handle * CombatStride + 28] = 4;
        }
        Assert.Equal(0, flow.Step(2, ref active));
        Assert.Equal(CombatState.NoActor, active);
        Assert.False(f.Game.GameOver);
    }

    [Fact]
    public void SavedOrdersComeBackAtTheEndExceptForTheDead()
    {
        var f = new Fixture();
        var order = f.Game.Flow.Order;
        f.Game.Orders.Issue(5, 15, 40, 41);
        f.Game.Orders.Issue(6, 15, 50, 51);
        order.SaveOrders();
        f.Game.Orders.Issue(5, 19, 1, 0);
        f.Game.Orders.Issue(6, 19, 2, 0);
        f.Game.Orders.SetHeaderKind(6, -1);        // sub_62BBA marks a dead actor's saved order
        order.RestoreOrders();
        Assert.Equal(15, f.Game.Orders.Kind(5));
        Assert.Equal(40, f.Game.Orders.Target(5));
        Assert.Equal(19, f.Game.Orders.Kind(6));
    }

    [Fact]
    public void TheEndOfCombatLiftsFallenMembersAndSelectsTheFirstLivingOne()
    {
        var f = new Fixture();
        f.Combat[0 * CombatStride + 28] = 3;           // member 0 is out, 0 hit points
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(0), 0);
        f.Combat[1 * CombatStride + 28] = 1;
        BinaryPrimitives.WriteInt16LittleEndian(f.Combat.AsSpan(1 * CombatStride), 7);
        f.Game.Flow.End.ResetParty();
        Assert.Equal(1, f.Combat[0 * CombatStride + 28]);
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(f.Combat.AsSpan(0)));
        Assert.False(f.Game.GameOver);
    }

    [Fact]
    public void ThePartyWipeSetsTheGameOverWord()
    {
        var f = new Fixture();
        var over = 0;
        f.Game.Flow.Links.GameOver = () => over++;
        for (var member = 0; member < 4; member++)
        {
            f.Combat[member * CombatStride + 28] = 5;  // dead: no member is lifted
            f.Game.Resolver.Visible.Set(0, f.Game.Resolver.Visible.Get(0));
            f.Game.Actors.SetVisibleIndex(member, 0);
        }
        f.Game.Flow.End.ResetParty();
        Assert.True(f.Game.GameOver);
        Assert.Equal(1, over);
    }
}
