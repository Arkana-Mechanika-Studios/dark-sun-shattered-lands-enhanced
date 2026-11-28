using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: the Combat and Powers functions of the batch through the C#. This file holds the record, turn and condition functions: the ammunition consumer
/// sub_63381 (exe 0x58D61), the item reset sub_644B6 (0x59E96), the slot scan sub_65148 (0x5AE08), the wait / delay command sub_637F4 (0x591D4), the periodic tick sub_8084E (0x783AE)
/// and the race-9 death check sub_831A7 (0x7ADB7). Each runs over a world loaded from the cells the bundle observed (<see cref="Batch23Rig"/>) and is compared with the original's exit bytes.
/// </summary>
public sealed class Batch23ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Batch23Rig.Ds(offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch23" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> ConsumeStates() => States(0x58D61);

    public static IEnumerable<object[]> DelayStates() => States(0x591D4);

    public static IEnumerable<object[]> ResetStates() => States(0x59E96);

    public static IEnumerable<object[]> SlotStates() => States(0x5AE08);

    public static IEnumerable<object[]> TickStates() => States(0x783AE);

    public static IEnumerable<object[]> DeathStates() => States(0x7ADB7);

    [Fact]
    public void TheIndexNamesBatchTwentyThreesTenFunctionsWithFourStatesEach()
    {
        var batch = Index.Functions.Where(f => f.Batch == "cr17-entry-batch23").ToList();
        Assert.Equal(10, batch.Count);
        Assert.Equal([0x1AE37, 0x1B097, 0x58D61, 0x591D4, 0x59E96, 0x5AA48, 0x5AE08, 0x783AE, 0x7ADB7, 0x84A1D], batch.Select(f => f.FileOffset).Order());
        Assert.All(batch, f => Assert.Equal(4, f.Cases.Count));
    }

    private Batch23Rig? Open(string function, string id, int words)
    {
        var rig = Batch23Rig.Build(Index, function, id, words, out var missing);
        if (rig is null)
        {
            output.WriteLine(missing);
            return null;
        }
        Assert.Null(rig.State.ContractProblem());
        Assert.Null(rig.Case.ExitProblem());
        return rig;
    }

    private void Finish(Batch23Rig rig, string function, string id, string what, params (int Start, int End)[] more)
    {
        var unhomed = rig.Unhomed(more);
        output.WriteLine($"{function} {id}: {what}: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    // orig: sub_63381 exe 0x58D61 (AttackList.Consume(item, entry, amount)); the list is the far buffer (args 0, 1)
    [Theory]
    [MemberData(nameof(ConsumeStates))]
    public void AnAmmunitionConsumeReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 5) is not { } rig)
        {
            return;
        }
        var a = rig.Case.Args;
        var listAt = Far.Linear(((long)a[1] << 16) | a[0]);
        var bytes = Batch23Rig.Observed(rig.State.Entry, listAt, ObjectGraphs.BufferSize);
        var left = new AttackList(bytes).Consume(rig.World, (short)a[2], (short)a[3], (short)a[4]);
        rig.CompareObjects();
        rig.Compare("the attack list", bytes, listAt);
        if ((ushort)left != rig.Case.Ax)
        {
            rig.Differences.Add($"the count left: original {rig.Case.Ax}, C# {left}");
        }
        Finish(rig, function, id, $"Consume(item {a[2]}, entry {a[3]}, {a[4]}) = {left}", (Ds(0x42C8), Ds(0x42C8) + 10), (Far.Image(0x377C, 5), Far.Image(0x377C, 5) + 1));
    }

    // orig: sub_644B6 exe 0x59E96 (AttackResolver.ResetItem(item))
    [Theory]
    [MemberData(nameof(ResetStates))]
    public void AnItemResetReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 1) is not { } rig)
        {
            return;
        }
        rig.World.Attacks.ResetItem((short)rig.Case.Args[0]);
        rig.CompareObjects();
        Finish(rig, function, id, $"ResetItem({rig.Case.Args[0]})");
    }

    // orig: sub_65148 exe 0x5AE08 (AttackList.FirstInSlot(count, slot)): the list is a near buffer of the data segment (arg 1), the slot is the constant 2 the caller pushes
    [Theory]
    [MemberData(nameof(SlotStates))]
    public void ASlotScanReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 2) is not { } rig)
        {
            return;
        }
        var a = rig.Case.Args;
        var listAt = Ds(a[1]);
        var bytes = Batch23Rig.Observed(rig.State.Entry, listAt, ObjectGraphs.BufferSize);
        var found = new AttackList(bytes).FirstInSlot(rig.World.CombatRecords, (short)a[0], 2);
        rig.CompareObjects();
        if ((ushort)found != rig.Case.Ax)
        {
            rig.Differences.Add($"the entry found: original {(short)rig.Case.Ax}, C# {found}");
        }
        Finish(rig, function, id, $"FirstInSlot(count {a[0]}, slot 2) = {found}");
    }

    // orig: sub_637F4 exe 0x591D4 (TurnOrder.Delay(handle, command)): the tables are 37BD:00D9 (initiative, 4 bytes a combatant), 37BD:01D5 (action words), 3931:0231 (wait flags)
    [Theory]
    [MemberData(nameof(DelayStates))]
    public void AWaitOrDelayReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 2) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var state = rig.World.CombatState;
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            if (ram.Covers(Far.Image(0x37BD, 0xD9 + 4 * pool), 2))
            {
                state.Initiative[pool] = (short)ram.Integer(Far.Image(0x37BD, 0xD9 + 4 * pool), 2, true, "initiative");
            }
            if (ram.Covers(Far.Image(0x37BD, 0x1D5 + 2 * pool), 2))
            {
                state.ActionWords[pool] = (ushort)ram.Integer(Far.Image(0x37BD, 0x1D5 + 2 * pool), 2, false, "action word");
            }
            if (ram.Covers(Far.Image(0x3931, 0x231 + pool), 1))
            {
                state.Waiting[pool] = ram.Bytes[Far.Image(0x3931, 0x231 + pool)];
            }
        }
        var a = rig.Case.Args;
        new TurnOrder(rig.World).Delay(a[0], a[1]);
        rig.CompareObjects();
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            rig.WordAt("initiative", Far.Image(0x37BD, 0xD9 + 4 * pool), state.Initiative[pool]);
            rig.WordAt("action word", Far.Image(0x37BD, 0x1D5 + 2 * pool), (short)state.ActionWords[pool]);
            rig.Compare("wait flag", [state.Waiting[pool]], Far.Image(0x3931, 0x231 + pool));
        }
        Finish(rig, function, id, $"Delay(handle {a[0]}, command {a[1]})");
    }

    // orig: sub_8084E exe 0x783AE (TurnConditions.PeriodicTick(handle, conditions)): args are the handle, the character record far pointer (+8 the counter), the combat record's
    // hit point word far pointer and the condition bytes far pointer; the heal itself is the effects engine's (Links.Heal), so the C# is checked up to the amount it asks for
    [Theory]
    [MemberData(nameof(TickStates))]
    public void APeriodicTickReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 7) is not { } rig)
        {
            return;
        }
        var ram = rig.State.Entry;
        var a = rig.Case.Args;
        var handle = (short)a[0];
        var hpAt = Far.Linear(((long)a[4] << 16) | a[3]);
        var conditionsAt = Far.Linear(((long)a[6] << 16) | a[5]);
        var conditions = ActorConditions.FromBytes(Batch23Rig.Observed(ram, conditionsAt, ActorConditions.Size));
        var state = rig.World.CombatState;
        state.MinuteClock = ram.Bytes[Far.Image(0x3C80, 1)];
        var healed = 0;
        var damaged = 0;
        rig.World.Flow.Links.Heal = (_, amount) => healed += amount;
        rig.World.Flow.Links.Damage = (_, amount) => damaged += amount;
        new TurnConditions(rig.World).PeriodicTick(handle, conditions);
        var pool = state.PoolIndex(handle);
        // the hit point word the original left includes the heal the effects engine applied (up to the character's maximum, which this state does not reach)
        var hp = state.Word(pool, 0) + healed;
        rig.Homed.Add((hpAt, hpAt + 2));
        if (rig.State.Exit.Integer(hpAt, 2, true, "the hp field") != hp)
        {
            rig.Differences.Add($"the hit points: original {rig.State.Exit.Integer(hpAt, 2, true, "the hp field")}, C# {hp} (healed {healed}, damaged {damaged})");
        }
        Finish(rig, function, id, $"PeriodicTick({handle}): healed {healed}, damaged {damaged}, hit points {hp}");
    }

    // orig: sub_831A7 exe 0x7ADB7 (PowerEngine.DeathCheck(target, source, ref result, level)): the roll advances the seed DS:4122; the no-kill branch leaves the result byte alone
    [Theory]
    [MemberData(nameof(DeathStates))]
    public void ARaceNineDeathCheckReplaysToTheOriginalsExitState(string function, string id)
    {
        if (Open(function, id, 4) is not { } rig)
        {
            return;
        }
        var a = rig.Case.Args;
        rig.World.Random.State = (uint)rig.State.Entry.Integer(Ds(0x4122), 4, false, "the random seed DS:4122");
        var result = PowerResult.None;
        rig.World.Powers.DeathCheck((short)a[0], (short)a[1], ref result, (byte)a[3]);
        rig.CompareObjects();
        rig.Homed.Add((Ds(0x4122), Ds(0x4122) + 4));
        var seed = rig.State.Exit.Integer(Ds(0x4122), 4, false, "the seed after");
        if (seed != rig.World.Random.State)
        {
            rig.Differences.Add($"the random seed DS:4122: original {seed:X8}, C# {rig.World.Random.State:X8}");
        }
        if (result != PowerResult.None)
        {
            rig.Differences.Add($"the result: the original left it unchanged, C# {result}");
        }
        Finish(rig, function, id, $"DeathCheck(target {a[0]}, source {a[1]}, level {a[3]}) = {result}");
    }
}
