using DarkSun.Content;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World functions of the recorded function entries: the angle-vector scaler sub_6A7EA exe 0x609FA (batch 18), the psionic level lowering sub_67079
/// exe 0x5CFA9, the effect application over a list sub_7ECF8 exe 0x765A8 and the power area markers sub_8CAAD exe 0x8527D (batch 19). Every call is loaded from typed cells
/// (the stack words after the return address, the angle table, the psionic bytes, the effect list and the timed queues), run through the ported method and compared
/// with the original's exit state.
/// </summary>
public sealed class WorldBatches1819ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(PowersEntryCase c, Projection p);

    private static readonly Dictionary<int, (int Words, Handler Run)> Handlers = new()
    {
        [0x59759] = (9, RotatedRectangle),
        [0x609FA] = (6, AngleVector),
        [0x5CFA9] = (2, Diminish),
        [0x765A8] = (7, ApplyToList),
        [0x8527D] = (9, AreaMarkers),
    };

    private static bool InBatches(EntryIndex.Function f) => f.Batch is "cr17-entry-batch18" or "cr17-entry-batch19" && f.Subsystem == "World";

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && InBatches(f) && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheBatchesWorldFunctionsWithFourStatesEach()
    {
        var world = Index.Functions.Where(InBatches).ToList();
        Assert.Equal([0x59759, 0x5CFA9, 0x609FA, 0x765A8, 0x8527D], world.Select(f => f.FileOffset).Order());
        Assert.All(world, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AWorldCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var (projection, difference) = Run(state);
        if (difference == NoGameFolder)
        {
            output.WriteLine("not replayed: " + difference);
            return;
        }
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var (words, run) = Handlers[state.FileOffset];
        var difference = run(PowersEntryCase.Load(state, words), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongScaledVectorOrPsionicLevelIsReportedAsADifference()
    {
        var (vector, missing) = Index.Open("sub_6A7EA", "b18-f0609fa-state01");
        var (level, _) = Index.Open("sub_67079", "b19-f05cfa9-state00");
        if (vector is null || level is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's y word one off
        var bytes = (byte[])vector.Exit.Bytes.Clone();
        bytes[0x5547C]++;
        Assert.Contains("differs", Run(vector.With(exit: vector.Exit.WithBytes(bytes))).Difference);
        // and the lowered level byte one off
        bytes = (byte[])level.Exit.Bytes.Clone();
        bytes[0x400DD]++;
        Assert.Contains("differs", Run(level.With(exit: level.Exit.WithBytes(bytes))).Difference);
    }

    private const string NoGameFolder = "no game folder (the effect visual rows come from DSUN.EXE)";

    private static string? Same(string what, long expected, long actual) => expected == actual ? null : $"{what}: the C# gives {actual:X}, the original {expected:X}";

    /// <summary>The angle table the scaler and the markers read (256 pairs of words from 0x404A0); a word the bundle did not observe is marked, since the original did not read it.</summary>
    private static (short X, short Y)[] AngleTable(EntryRam entry)
    {
        const int at = 0x404A0;
        short Word(int linear) => entry.Covers(linear, 2) ? (short)entry.Integer(linear, 2, true, "an angle table word") : short.MinValue;
        return [.. Enumerable.Range(0, 256).Select(k => (Word(at + 4 * k), Word(at + 4 * k + 2)))];
    }

    // orig: sub_63D79 exe 0x59759 (PowerEngine.RotatedRectangle): (x1, y1, x2, y2, width, flag, sight, mask, list near); the ends are turned in place in the argument words and
    // the creatures inside go to the sorted (distance, handle) list at DS:list, four bytes each; AX is how many
    private static string? RotatedRectangle(PowersEntryCase c, Projection p)
    {
        var a = c.Args;
        var cells = new WorldEntryCase(c.State);
        var world = cells.World();
        world.Areas.AngleTable = AngleTable(c.Ram);
        var list = new List<(int Handle, int Distance)>();
        short x1 = (short)a[0], y1 = (short)a[1], x2 = (short)a[2], y2 = (short)a[3];
        world.Powers.RotatedRectangle(ref x1, ref y1, ref x2, ref y2, (short)a[4], (short)a[5], a[6] != 0, (byte)a[7], list);
        p.Cell("the sorted list", WorldRam.Ds(a[8]), [.. list.SelectMany(e => BitConverter.GetBytes((short)e.Distance).Concat(BitConverter.GetBytes((short)e.Handle)))]);
        var frame = c.State.Payload.GetProperty("stack_frame");
        var arguments = frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + 4;
        p.Cell("the turned ends in the argument words", arguments, [.. new[] { x1, y1, x2, y2 }.SelectMany(BitConverter.GetBytes)]);
        p.Homeless("the scratch words 3781:036B (written by the helper sub_18A24, no C# field)", PowersEntryCase.Image(0x3781, 0x36B), 0x10);
        return Same("AX", c.Ax, (ushort)list.Count);
    }

    // orig: sub_6A7EA exe 0x609FA (PowerEngine.AngleVector): (angle, radius, far x pointer, far y pointer); the two scaled words go through the pointers and AX is the y word
    private static string? AngleVector(PowersEntryCase c, Projection p)
    {
        var world = c.World();
        world.Areas.AngleTable = AngleTable(c.Ram);
        var a = c.Args;
        var returned = world.Powers.AngleVector((short)a[0], (short)a[1], out var x, out var y);
        p.Word("the x word", Far.Linear(((long)a[3] << 16) | a[2]), x);
        p.Word("the y word", Far.Linear(((long)a[5] << 16) | a[4]), y);
        return Same("AX", c.Ax, (ushort)returned);
    }

    // orig: sub_67079 exe 0x5CFA9 (SpellMemory.Diminish): (member, power); the five-bit level at bits 3..7 of the byte 37F0:0077 + 0x22 * member + power drops by one for a known power
    // above level 1; AX is 1 when it was lowered. Only that byte is observed, so only it is loaded
    private static string? Diminish(PowersEntryCase c, Projection p)
    {
        var world = c.World();
        var (member, power) = (c.Args[0], c.Args[1]);
        var index = member * 0x22 + power;
        var at = PowersEntryCase.Image(0x37F0, 0x77) + index;
        world.CombatState.PowerFlags[index] = c.Ram.Read(at, 1, "the psionic byte")[0];
        var lowered = new SpellMemory(world).Diminish(member, power);
        p.Cell("the psionic byte", at, [world.CombatState.PowerFlags[index]]);
        return Same("AX", c.Ax, lowered ? 1 : 0);
    }

    // orig: sub_7ECF8 exe 0x765A8 (EffectListOperations.ApplyToList): (list near, count, source, parameter, kind, duration, auxiliary); the handle is the word at +2 of each four-byte list
    // entry; a negative kind removes the owner's effects of that kind (the effect list DS:1E24 / 3BF6:0106 and the timed queues change)
    private static string? ApplyToList(PowersEntryCase c, Projection p)
    {
        var a = c.Args;
        var world = c.TimedWorld();
        var count = (sbyte)a[1];
        var listAt = WorldRam.Ds(a[0]);
        var handles = Enumerable.Range(0, Math.Max((int)count, 0)).Select(i => (short)c.Ram.Integer(listAt + 4 * i + 2, 2, true, "a list handle")).ToArray();
        EffectListOperations.ApplyToList(world.Effects!, handles, count, (short)a[2], (short)a[3], (sbyte)a[4], (short)a[5], (byte)a[6]);
        c.ProjectEffectsAndQueues(p, world, queues: true);
        // the object search latches the removal leaves: the last field type 377C:0005, the last field address DS:42C8 and error DS:42D0, and the reference catalog entry 3972:124E
        p.Homeless("the last field type", PowersEntryCase.Image(0x377C, 5), 1);
        p.Homeless("the last field address and error", PowersEntryCase.Image(0x4356, 0x42C8), 10);
        p.Homeless("the catalog reference entry", PowersEntryCase.Image(0x3972, 0x124E), 6);
        return null;
    }

    // orig: sub_8CAAD exe 0x8527D (PowerEngine.AreaMarkers): (descriptor, source, x1, y1, x2, y2, spacing, list near, room); the points go to the list as (x, y) word pairs, AX is how many
    private static string? AreaMarkers(PowersEntryCase c, Projection p)
    {
        var a = c.Args;
        var cells = new WorldEntryCase(c.State);
        var world = new GameWorld(cells.ObjectsWithCharacters(), cells.Actors(), cells.Registers(), new TriggerTable(0), new LoggedScriptWorld(_ => { })) { Map = cells.Grid().Grid };
        if (GameDirectory.Locate() is not { } folder)
        {
            return NoGameFolder;
        }
        var table = c.ExecutableTable();
        table.Objects = world.Objects;
        world.PowerTable = table;
        // the effect visual rows and the reach tables come from the player's executable
        world.Powers.GateTables = PowerGateTables.FromExecutable(TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE")));
        world.Areas.AngleTable = AngleTable(c.Ram);
        var room = (short)a[8];
        var points = new OutlinePoint[Math.Max((int)room, 0)];
        var made = world.Powers.AreaMarkers((short)a[0], (short)a[1], (short)a[2], (short)a[3], (short)a[4], (short)a[5], (short)a[6], points, room);
        p.Cell("the marker points", WorldRam.Ds(a[7]), [.. points.SelectMany(q => BitConverter.GetBytes(q.X).Concat(BitConverter.GetBytes(q.Y)))]);
        // the original's own parameters are stack cells it counts down and moves in place (the room, the first point), and a helper leaves scratch words in three six-byte
        // records at 3781:036B (the same cells the rectangle collector's helper sub_18A24 writes in batch 18): neither has a C# field
        var frame = c.State.Payload.GetProperty("stack_frame");
        p.Homeless("the callee's argument cells", frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + 4, 2 * 9);
        p.Homeless("the geometry scratch 3781:036B", PowersEntryCase.Image(0x3781, 0x36B), 0x10);
        return Same("AX", c.Ax, (ushort)made);
    }
}
