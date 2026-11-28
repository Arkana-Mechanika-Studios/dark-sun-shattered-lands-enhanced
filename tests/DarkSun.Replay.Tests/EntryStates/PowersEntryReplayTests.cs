using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries: the eleven Powers functions (44 captured calls) replayed through the C#. Each state is loaded from the typed cells of
/// <see cref="PowersEntryCase"/>, run through the C# method named in map.csv, and compared on the returned register, the cells the original wrote
/// (none in this batch) and every other observed byte (unchanged). A state whose private objects are absent returns early with the reason.
/// </summary>
public sealed class PowersEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    // exe offset -> stack words after the return address
    private static readonly Dictionary<int, int> Arguments = new()
    {
        [0x5E01C] = 2, [0x7678C] = 2, [0x78BA0] = 0, [0x7A9D8] = 1, [0x7BD9C] = 1, [0x7C301] = 1, [0x7C6D2] = 0, [0x7C72D] = 0,
        [0x7C01D] = 1, [0x7C047] = 1, [0x7C129] = 1,
    };

    public static IEnumerable<object[]> States() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch05")
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheElevenPowersFunctions()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch05").ToList();
        Assert.Equal(Arguments.Keys.Order(), functions.Select(f => f.FileOffset).Order());
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void APowersCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, Arguments[state.FileOffset]);
        Assert.Null(c.ExitProblem());
        Assert.Empty(state.Writes());
        var outcome = Replay(c, out var detail);
        output.WriteLine($"{function} {id}: {outcome ?? "equal"} ({detail})");
        Assert.Null(outcome);
    }

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: original {expected:X}, C# {actual:X}";

    private static string? Replay(PowersEntryCase c, out string detail)
    {
        detail = "";
        var a = c.Args;
        switch (c.State.FileOffset)
        {
            case 0x5E01C: // SpellMemory.CanLearn(member, spell) = !Holds: the byte 3800:0168 + 0x8A * member + spell
            {
                var world = c.World();
                c.Bytes(0x3800, 0x168, 4 * 0x8A, "the party spell bytes").CopyTo(world.CombatAi.Book.PartyBytes, 0);
                var got = new SpellMemory(world).CanLearn(a[0], a[1]);
                detail = $"member {a[0]} spell {a[1]} -> {got}";
                return Same("AX", c.Ax, got ? 1 : 0);
            }
            case 0x7678C: // PowerEffects.EffectStrength(actor, kind): the effect list 3BF6:0106 and its count DS:1E24
            {
                var world = c.World(effects: true);
                var got = new PowerEffects(world).EffectStrength((short)a[0], (short)a[1]);
                detail = $"actor {a[0]} kind {a[1]}, {world.Effects!.Table.Count} effects -> {got}";
                return Same("AX", c.Ax, (ushort)got);
            }
            case 0x78BA0: // overlay 183 offset 0: returns 1, which the gate (sub_82475) reads as "not rejected" for keys 18, 53, 75, 111, 180
            {
                // the function has no C# method of its own: it is the gate's `break`. The party's first member (a real combatant of the state)
                // is run through the gate with each of the five keys and a clean condition set: none rejects, as the original's nonzero AX makes it
                var world = c.World(objects: true);
                world.PowerTable = ExecutablePowerTable.FromRecords(c.Descriptors());
                var clean = ActorConditions.FromBytes(new byte[ActorConditions.Size]);
                foreach (var key in new short[] { 18, 53, 75, 111, 180 })
                {
                    if (world.Powers.Ineligible(0, 0, clean, key, 0, 0))
                    {
                        return $"C# rejects the key {key}, the original's constant 1 does not";
                    }
                }
                detail = "the constant 1; the five keys never reject";
                return Same("AX", c.Ax, 1);
            }
            case 0x7A9D8: // the save category map DS:1E75 (ten words)
            {
                var words = c.Bytes(0x4356, 0x1E75, 20, "the save category map");
                for (var i = 0; i < 10; i++)
                {
                    if (BitConverter.ToInt16(words, 2 * i) != PowerEngine.SaveCategoryMap[i])
                    {
                        return $"map word {i}: original {BitConverter.ToInt16(words, 2 * i)}, C# {PowerEngine.SaveCategoryMap[i]}";
                    }
                }
                detail = $"category {a[0]} -> {PowerEngine.SaveCategoryMap[a[0]]}";
                return Same("AX", c.Ax, PowerEngine.SaveCategoryMap[a[0]]);
            }
            case 0x7BD9C: // GroupOneToThree(descriptor): the group byte 3FB9:019C + 7 * descriptor
            {
                var world = c.World();
                world.CombatAi.Tables = AiTables.FromExecutable(c.ExecutableWithPowerBlock());
                var got = world.Powers.GroupOneToThree((short)a[0]);
                detail = $"descriptor {a[0]} -> {got}";
                return Same("AX", c.Ax, got ? 1 : 0);
            }
            case 0x7C301: // HasLongRange(power): RangeAtLevel(power, 1) > 0x1C over the descriptors 3CB4:0030
            {
                var world = c.World();
                world.Targeting.Powers = ExecutablePowerTable.FromRecords(c.Descriptors());
                var got = world.Powers.HasLongRange((short)a[0]);
                detail = $"power {a[0]} -> {got}";
                return Same("AL", c.Ax & 0xFF, got ? 1 : 0);
            }
            case 0x7C6D2 or 0x7C72D: // InListedRegion(): the region context 377E:0021 (sub_84B1D is a near call of sub_84AC2)
            {
                var world = c.World();
                world.Registers.RegionContext = (short)c.Word(0x377E, 0x21, "the region context");
                var got = world.Powers.InListedRegion();
                detail = $"region {world.Registers.RegionContext} -> {got}";
                return Same("AX", c.Ax, got ? 1 : 0);
            }
            case 0x7C01D or 0x7C047 or 0x7C129: // the class level maxima over the combat and character records of the handle
            {
                var world = c.World(objects: true);
                var pools = (world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Combatant)!.ToArray(), world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Character)!.ToArray());
                var engine = world.Powers;
                var got = c.State.FileOffset switch
                {
                    0x7C01D => engine.StatMaxAll((short)a[0]),
                    0x7C047 => engine.StatMaxTop((short)a[0]),
                    _ => engine.StatMaxHigh((short)a[0]),
                };
                detail = $"handle {a[0]} -> {got}";
                if (!pools.Item1.AsSpan().SequenceEqual(world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Combatant)) ||
                    !pools.Item2.AsSpan().SequenceEqual(world.Objects.Pool(DarkSun.Core.Objects.ObjectKind.Character)))
                {
                    return "the C# changed a record the original did not write";
                }
                return Same("AX", c.Ax, (ushort)got);
            }
            default:
                return $"no C# seam is mapped for exe {c.State.FileOffset:X}";
        }
    }

    // ---- the recorded function entries: seven Powers functions (28 calls) ----

    // exe offset -> stack words after the return address
    private static readonly Dictionary<int, int> BatchEightArguments = new()
    {
        [0x7678C] = 2, [0x76803] = 2, [0x790D2] = 4, [0x7911E] = 8, [0x7AD8A] = 1, [0x7ADA0] = 2, [0x7BCE2] = 4,
    };

    public static IEnumerable<object[]> BatchEightStates() => Index.Functions.Where(f => f.Backend == "fequiv_rt" && f.Batch == "cr17-entry-batch08" && f.Subsystem == "Powers")
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheSevenPowersFunctionsOfBatchEight()
    {
        var functions = Index.Functions.Where(f => f.Batch == "cr17-entry-batch08" && f.Subsystem == "Powers").ToList();
        Assert.Equal(BatchEightArguments.Keys.Order(), functions.Select(f => f.FileOffset).Order());
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(BatchEightStates))]
    public void ABatchEightPowersCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var c = PowersEntryCase.Load(state, BatchEightArguments[state.FileOffset]);
        Assert.Null(c.ExitProblem());
        var projection = new Projection();
        var outcome = ReplayBatchEight(c, projection, out var detail) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {outcome ?? "equal"} ({detail})");
        Assert.Null(outcome);
    }

    /// <summary>The deferred stack of a fresh engine against the cells DS:1E74 (top), 3E3F:0000 (14-byte records).</summary>
    private static string? DeferredPush(PowersEntryCase c, Projection p, Action<PowerEngine> call, int[] writtenBytes, out string detail)
    {
        // the C# stack starts empty; the state must too (a state pushed on a non-empty stack would need the records loaded)
        var top = (sbyte)c.Ram.Integer(PowersEntryCase.Image(0x4356, 0x1E74), 1, true, "the deferred top DS:1E74");
        detail = $"top {top} before";
        if (top != -1)
        {
            return $"the state's deferred top is {top}, the C# loader starts empty";
        }
        var world = c.World();
        call(world.Powers);
        var slot = world.Powers.DeferredTop;
        var record = world.Powers.DeferredRecord(slot).ToArray();
        var at = PowersEntryCase.Image(0x3E3F, slot * 14);
        // only the bytes the original writes are projected: the others of the record keep whatever the image held
        foreach (var offset in writtenBytes)
        {
            p.Cell($"deferred record {slot} +{offset}", at + offset, [record[offset]]);
        }
        p.Cell("the deferred top DS:1E74", PowersEntryCase.Image(0x4356, 0x1E74), [(byte)world.Powers.DeferredTop]);
        detail += $", top {slot} after; record {Convert.ToHexString(record)}";
        return null;
    }

    private static string? ReplayBatchEight(PowersEntryCase c, Projection p, out string detail)
    {
        detail = "";
        var a = c.Args;
        switch (c.State.FileOffset)
        {
            case 0x7678C: // EffectStrength(actor, kind 69): the sum of the caster levels (sub_89636) of the actor's kind-69 effects
            {
                var world = c.World(objects: true, effects: true);
                world.PowerTable = c.ExecutableTable();
                var table = world.Effects!.Table;
                var held = Enumerable.Range(0, table.Count).Where(i => table.Owner(i) == (short)a[0] && table.Kind(i) == (byte)a[1]).ToList();
                var got = new PowerEffects(world).EffectStrength((short)a[0], (short)a[1]);
                c.ProjectEffectsAndQueues(p, world, queues: false);
                detail = $"actor {a[0]} kind {a[1]}: {held.Count} records [{string.Join(", ", held.Select(i => $"source {table.Source(i)} power {table.Parameter(i)}"))}] -> {got}";
                return Same("AX", c.Ax, (ushort)got);
            }
            case 0x76803: // RemoveEffect(actor, kind 69): the countdown of each such effect, none counting down here
            {
                var world = c.World(objects: true, effects: true);
                world.PowerTable = c.ExecutableTable();
                var table = world.Effects!.Table;
                var held = Enumerable.Range(0, table.Count).Where(i => table.Owner(i) == (short)a[0] && table.Kind(i) == (byte)a[1]).ToList();
                new PowerEffects(world).RemoveEffect((short)a[0], (short)a[1]);
                c.ProjectEffectsAndQueues(p, world, queues: false);
                detail = $"actor {a[0]} kind {a[1]}: {held.Count} records, countdowns [{string.Join(", ", held.Select(i => table.Countdown(i)))}] (nonzero would count down)";
                return null;
            }
            case 0x790D2: // EnqueueCast(target, source, descriptor, level): words +0 +2 +4 and byte +12 only
                return DeferredPush(c, p, e => e.EnqueueCast((short)a[0], (short)a[1], (short)a[2], (byte)a[3]), [0, 1, 2, 3, 4, 5, 12], out detail);
            case 0x7911E: // EnqueueCore: the whole 14-byte record
                return DeferredPush(c, p, e => e.EnqueueCore((short)a[0], (short)a[1], (short)a[2], a[3], a[4], (short)a[5], (byte)a[6], (byte)a[7]),
                    [.. Enumerable.Range(0, 14)], out detail);
            case 0x7AD8A: // QueueSelfCast(actor) = EnqueueCast(actor, actor, 191, 6)
                return DeferredPush(c, p, e => e.QueueSelfCast((short)a[0]), [0, 1, 2, 3, 4, 5, 12], out detail);
            case 0x7ADA0: // QueueNullCast(target, source) = EnqueueCast(target, source, 192, 6)
                return DeferredPush(c, p, e => e.QueueNullCast((short)a[0], (short)a[1]), [0, 1, 2, 3, 4, 5, 12], out detail);
            case 0x7BCE2: // AddTemporaryHitPoints(target, source, auxiliary, descriptor): the checked insertion of kind 69 for 600, then RestoreStatus
            {
                var world = c.TimedWorld();
                world.Powers.AddTemporaryHitPoints((short)a[0], (short)a[1], (byte)a[2], (short)a[3]);
                // the original copies 12 payload bytes of the new timed row from its caller's stack, 9 of them past the {owner, serial} it built: uninitialised stack
                // (DIVERGENCE in TimedEventQueue.Insert, which pads with zeros). They are never read (kind 7 reads owner and serial): the C# rows take the original's there
                var rows = world.Time.Queue.Rows(0);
                var original = c.State.Exit.Read(Far.Linear(c.Ram.Integer(PowersEntryCase.Image(0x4356, 0x2FBE), 4, false, "queue 0 pointer")), rows.Length, "queue 0 exit");
                var residue = new List<string>();
                for (var i = 0; i < rows.Length; i++)
                {
                    if (rows[i] != original[i] && i % 17 >= 8)
                    {
                        if (rows[i] != 0)
                        {
                            return $"queue 0 byte {i}: C# {rows[i]:X2}, expected zero padding";
                        }
                        residue.Add($"{i / 17}.{i % 17}={original[i]:X2}");
                        rows[i] = original[i];
                    }
                }
                c.ProjectEffectsAndQueues(p, world, queues: true, queue0: rows);
                detail = $"target {a[0]} source {a[1]} -> {world.Effects!.Table.Count} effects, queue 0 {world.Time.Queue.Count(0)} rows; stack residue in payload bytes (row.offset) {string.Join(" ", residue)}";
                return null;
            }
            default:
                return $"no C# seam is mapped for exe {c.State.FileOffset:X}";
        }
    }
}
