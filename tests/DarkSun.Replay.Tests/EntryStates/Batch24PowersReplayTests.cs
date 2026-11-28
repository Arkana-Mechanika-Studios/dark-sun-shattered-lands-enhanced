using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Powers pair: the poison tick sub_80E1B (exe 0x7897B, PowerEngine.ConditionTick) and the rest script's power application sub_885E2 (exe 0x809A2,
/// PowerEngine.RestScript), both through the per-target engine sub_80F98 over a world loaded from the cells the bundle observed.
/// </summary>
public sealed class Batch24PowersReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private static int Ds(int offset) => Far.Image(0x4356, offset);

    public static IEnumerable<object[]> States(int offset) => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch24" && f.FileOffset == offset)
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    public static IEnumerable<object[]> TickStates() => States(0x7897B);

    public static IEnumerable<object[]> RestStates() => States(0x809A2);

    private (PowersEntryCase? Case, EntryState? State) Open(string function, string id, int words)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return (null, null);
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, words);
        Assert.Null(c.ExitProblem());
        return (c, state);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    // the world of the per-target engine over the cells the bundle observed: the objects of the rig (the player's layout), the effect list with its services, the descriptors and masks,
    // the gate tables of DSUN.EXE, the timed queues and the random seed
    private Batch23Rig? PowerRig(string function, string id, int words)
    {
        var rig = Batch23Rig.Build(Index, function, id, words, out var missing, full: true, effects: e => new ActorEffects(
            new EffectTable(e.Ram.Read(PowersEntryCase.Image(0x3BF6, 0x106), EffectTable.BlockSize + EffectTable.RecordSize, "the effect list"), e.Word(0x4356, 0x1E24, "the effect count DS:1E24")),
            UnportedEffectServices.Instance));
        if (rig is null)
        {
            output.WriteLine(missing);
            return null;
        }
        Assert.Null(rig.State.ContractProblem());
        Assert.Null(rig.Case.ExitProblem());
        var c = rig.Case;
        var world = rig.World;
        world.Effects!.Services = world.EffectServices;
        Assert.Equal((sbyte)c.Ram.Integer(Ds(0x9B70), 1, true, "the clock divisor DS:9B70"), world.Time.Divisor);
        world.Time.Queue.Load(0, c.Ram.Read(Far.Linear(c.Ram.Integer(Ds(0x2FBE), 4, false, "queue 0 pointer")), 100 * 17, "queue 0"), c.Word(0x4356, 0x2FC6, "queue 0 count"));
        world.Time.Queue.Load(1, c.Ram.Read(Far.Linear(c.Ram.Integer(Ds(0x2FC2), 4, false, "queue 1 pointer")), 50 * 17, "queue 1"), c.Word(0x4356, 0x2FC8, "queue 1 count"));
        world.PowerTable = c.ExecutableTable();
        world.Powers.GateTables = PowerGateTables.FromExecutable(TestInputs.ReadGameFile(Path.Combine(GameDirectory.Locate()!, "DSUN.EXE")));
        world.Random.State = (uint)c.Ram.Integer(Ds(0x4122), 4, false, "the random seed DS:4122");
        // the combat scratch, where the original observed it
        var ram = c.Ram;
        var state = world.CombatState;
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            if (ram.Covers(PowersEntryCase.Image(0x37BD, 0xD9 + 4 * pool), 2))
            {
                state.Initiative[pool] = (short)ram.Integer(PowersEntryCase.Image(0x37BD, 0xD9 + 4 * pool), 2, true, "initiative");
            }
            if (ram.Covers(PowersEntryCase.Image(0x37BD, 0x1D5 + 2 * pool), 2))
            {
                state.ActionWords[pool] = (ushort)ram.Integer(PowersEntryCase.Image(0x37BD, 0x1D5 + 2 * pool), 2, false, "action word");
            }
            if (ram.Covers(PowersEntryCase.Image(0x37BD, 0xAF + pool), 1))
            {
                state.Acted[pool] = ram.Bytes[PowersEntryCase.Image(0x37BD, 0xAF + pool)];
            }
        }
        if (ram.Covers(PowersEntryCase.Image(0x37BD, 4), 2))
        {
            state.DeathCount = (short)ram.Integer(PowersEntryCase.Image(0x37BD, 4), 2, true, "the death count");
        }
        for (var k = 0; k < CombatState.Pool; k++)
        {
            if (ram.Covers(PowersEntryCase.Image(0x37BD, 7 + 2 * k), 2))
            {
                state.DeathQueue[k] = (short)ram.Integer(PowersEntryCase.Image(0x37BD, 7 + 2 * k), 2, true, "a death queue word");
            }
        }
        return rig;
    }

    /// <summary>The cells the engine leaves: the objects, the effect list, the timed queues and the random seed; the row bytes after the owner and serial of a new timed row are caller-stack residue.</summary>
    private static string Compare(Batch23Rig rig)
    {
        var c = rig.Case;
        var world = rig.World;
        rig.CompareFull();
        // the combat scratch the death of a combatant leaves: its initiative and action words (cleared by GrantActions), its acted flag and the death queue
        var state = world.CombatState;
        for (var pool = 0; pool < CombatState.Pool; pool++)
        {
            rig.WordAt("initiative", PowersEntryCase.Image(0x37BD, 0xD9 + 4 * pool), state.Initiative[pool]);
            rig.WordAt("action word", PowersEntryCase.Image(0x37BD, 0x1D5 + 2 * pool), (short)state.ActionWords[pool]);
            rig.Compare("acted flag", [state.Acted[pool]], PowersEntryCase.Image(0x37BD, 0xAF + pool));
        }
        rig.WordAt("the death count 37BD:0004", PowersEntryCase.Image(0x37BD, 4), state.DeathCount);
        for (var k = 0; k < 2; k++)
        {
            rig.WordAt("a death queue word 37BD:0007", PowersEntryCase.Image(0x37BD, 7 + 2 * k), state.DeathQueue[k]);
        }
        var work = world.DistanceCells;
        rig.Compare("the distance work 37B7:000B", [.. BitConverter.GetBytes(work.AbsDx).Concat(BitConverter.GetBytes(work.AbsDy))], PowersEntryCase.Image(0x37B7, 0xB));
        rig.Compare("the distance work 37B7:0011", [.. BitConverter.GetBytes(work.SignX).Concat(BitConverter.GetBytes(work.SignY))], PowersEntryCase.Image(0x37B7, 0x11));
        rig.Compare("the distance work 37B7:0017", [.. BitConverter.GetBytes(work.SourceX).Concat(BitConverter.GetBytes(work.SourceY))], PowersEntryCase.Image(0x37B7, 0x17));
        // the object accessor's field latch DS:42C8 and type latch 377C:0005 are scratch of the accessor (the C# reads fields directly)
        rig.Homed.Add((Ds(0x42C8), Ds(0x42C8) + 4));
        rig.Homed.Add((PowersEntryCase.Image(0x377C, 5), PowersEntryCase.Image(0x377C, 5) + 1));
        rig.Compare("the effect list", world.Effects!.Table.Bytes[..EffectTable.BlockSize].ToArray(), PowersEntryCase.Image(0x3BF6, 0x106));
        rig.WordAt("the effect count DS:1E24", Ds(0x1E24), world.Effects.Table.Count);
        var residue = new List<string>();
        for (var queue = 0; queue < 2; queue++)
        {
            var at = Far.Linear(c.Ram.Integer(Ds(queue == 0 ? 0x2FBE : 0x2FC2), 4, false, "queue pointer"));
            var rows = world.Time.Queue.Rows(queue);
            // the original copies 12 payload bytes of a new timed row from its caller's stack, 9 of them past the {owner, serial} it built: uninitialised stack (DIVERGENCE in
            // TimedEventQueue.Insert, which pads with zeros). Kind 7 reads owner and serial only: the C# bytes there are zero, and they take the original's
            for (var i = 0; i < rows.Length; i++)
            {
                if (rig.State.Exit.Covers(at + i, 1) && rows[i] != rig.State.Exit.Bytes[at + i] && i % 17 >= 8 && rows[i] == 0)
                {
                    residue.Add($"{queue}:{i / 17}.{i % 17}={rig.State.Exit.Bytes[at + i]:X2}");
                    rows[i] = rig.State.Exit.Bytes[at + i];
                }
            }
            rig.Compare($"timed queue {queue}", rows, at);
        }
        rig.WordAt("timed queue 0 count DS:2FC6", Ds(0x2FC6), world.Time.Queue.Count(0));
        rig.WordAt("timed queue 1 count DS:2FC8", Ds(0x2FC8), world.Time.Queue.Count(1));
        var seed = Ds(0x4122);
        rig.Compare("the random seed DS:4122", BitConverter.GetBytes((uint)world.Random.State), seed);
        return string.Join(" ", residue);
    }

    private void Finish(Batch23Rig rig, string function, string id, string what, string residue)
    {
        var unhomed = rig.Unhomed();
        output.WriteLine($"{function} {id}: {what}: {(rig.Differences.Count == 0 ? "equal" : string.Join("; ", rig.Differences))}; stack residue in new timed rows (queue:row.byte) [{residue}]; unmapped writes [{string.Join(", ", unhomed)}]");
        Assert.Empty(rig.Differences);
        Assert.Empty(unhomed);
    }

    // orig: sub_80E1B exe 0x7897B (PowerEngine.ConditionTick(actor, kind)): 2d4 for every kind, kind 1 (poison) hurts the actor through sub_80F98; the hook answers 1
    [Theory]
    [MemberData(nameof(TickStates))]
    public void APoisonTickReplaysToTheOriginalsExitState(string function, string id)
    {
        if (GameDirectory.Locate() is null || PowerRig(function, id, 2) is not { } rig)
        {
            output.WriteLine("not replayed: no game folder or private objects");
            return;
        }
        var a = rig.Case.Args;
        var returned = rig.World.Powers.ConditionTick((short)a[0], (short)a[1]);
        var residue = Compare(rig);
        if ((ushort)returned != rig.Case.Ax)
        {
            rig.Differences.Add($"AX: original {rig.Case.Ax:X}, C# {returned:X}");
        }
        Finish(rig, function, id, $"ConditionTick(actor {a[0]}, kind {a[1]})", residue);
    }

    // orig: sub_885E2 exe 0x809A2 (PowerEngine.RestScript(descriptor, target, caster, ability)): sub_80F98 with the caster's allegiance, distance 8 and level 99; AX is the result byte
    [Theory]
    [MemberData(nameof(RestStates))]
    public void ARestScriptPowerReplaysToTheOriginalsExitState(string function, string id)
    {
        if (GameDirectory.Locate() is null || PowerRig(function, id, 4) is not { } rig)
        {
            output.WriteLine("not replayed: no game folder or private objects");
            return;
        }
        var a = rig.Case.Args;
        var result = rig.World.Powers.RestScript((short)a[0], (short)a[1], (short)a[2], (byte)a[3]);
        var residue = Compare(rig);
        if ((byte)result != (rig.Case.Ax & 0xFF))
        {
            rig.Differences.Add($"AL: original {rig.Case.Ax & 0xFF:X}, C# {(byte)result:X}");
        }
        Finish(rig, function, id, $"RestScript(descriptor {a[0]}, target {a[1]}, caster {a[2]}, ability {a[3]}) = {result}", residue);
    }
}
