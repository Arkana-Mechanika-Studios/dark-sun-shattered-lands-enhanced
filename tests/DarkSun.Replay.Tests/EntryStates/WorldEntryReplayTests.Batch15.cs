using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The World functions of the recorded function entries: the effect outline routines of overlay 163 (sub_6A19F, sub_6A210, sub_6A30B, sub_6A336) and the effect countdown
/// setter sub_7F052. Each captured call is loaded from typed cells (the point list in the data segment, the angle table the point turn reads, the effect list), run through the
/// ported method, and compared with the original's exit: the returned count, the point list, the distance work cells the turn leaves, the room argument the ring counts down and
/// the changed effect byte.
/// </summary>
public sealed class WorldBatch15ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(WorldEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x603AF] = (c, p) => Outline(c, p, Shape.Edge),
        [0x60420] = (c, p) => Outline(c, p, Shape.Rectangle),
        [0x6051B] = (c, p) => Outline(c, p, Shape.FullRing),
        [0x60546] = (c, p) => Outline(c, p, Shape.Ring),
        [0x76902] = SetCountdown,
    };

    private enum Shape { Edge, Rectangle, FullRing, Ring }

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "World" && f.Batch == "cr17-entry-batch15" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatchFifteensFiveWorldFunctionsWithFourStatesEach()
    {
        var world = Index.Functions.Where(f => f.Batch == "cr17-entry-batch15" && f.Subsystem == "World").ToList();
        Assert.Equal([0x603AF, 0x60420, 0x6051B, 0x60546, 0x76902], world.Select(f => f.FileOffset));
        Assert.All(world, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AnEffectOutlineOrCountdownCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var (projection, difference) = Run(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new WorldEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongPointOrCountdownIsReportedAsADifference()
    {
        var (edge, missing) = Index.Open("sub_6A19F", "b15-f0603af-state00");
        var (countdown, _) = Index.Open("sub_7F052", "b15-f076902-state00");
        if (edge is null || countdown is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's exit has the first point's x one off (the list at DS:9E1A)
        var bytes = (byte[])edge.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0x9E1A)]++;
        Assert.Contains("the point list differs", Run(edge.With(exit: edge.Exit.WithBytes(bytes))).Difference);
        // and the countdown byte of the effect record one off
        bytes = (byte[])countdown.Exit.Bytes.Clone();
        bytes[Far.Image(0x3BF6, 0x106) + 8]++;
        Assert.Contains("the effect list differs", Run(countdown.With(exit: countdown.Exit.WithBytes(bytes))).Difference);
    }

    /// <summary>The angle table the point turn and the angle search read (256 pairs of words from 0x404A0); a word the bundle did not observe is marked, since the original did not read it.</summary>
    private static (short X, short Y)[] AngleTable(WorldEntryCase c)
    {
        const int at = 0x404A0;
        short Word(int linear) => c.Entry.Covers(linear, 2) ? (short)c.Entry.Integer(linear, 2, true, "an angle table word") : short.MinValue;
        return [.. Enumerable.Range(0, 256).Select(k => (Word(at + 4 * k), Word(at + 4 * k + 2)))];
    }

    // orig: sub_6A19F exe 0x603AF (EffectOutlines.EdgePoints), sub_6A210 exe 0x60420 (RectangleOutline), sub_6A30B exe 0x6051B (FullRingPoints) and sub_6A336 exe 0x60546
    // (RingPoints): (arguments..., list near in DS, room) far; the points go to the list as (x, y) word pairs; every point is turned by sub_6A55A, which works in the distance
    // cells 37B7:000B.. (DistanceWork) and reads the angle table; sub_6A336 counts its room argument (a stack cell) down once per point
    private static string? Outline(WorldEntryCase c, Projection p, Shape shape)
    {
        var world = c.World();
        world.Areas.AngleTable = AngleTable(c);
        var outlines = new EffectOutlines(world, world.Powers.RotatePoint, (_, _) => throw new InvalidOperationException("the outlines draw no random numbers"));
        short A(int i) => (short)c.Argument(i, far: true);
        var listIndex = shape == Shape.Ring ? 8 : 6;
        var (list, room) = (c.Argument(listIndex, far: true), A(listIndex + 1));
        var listAt = WorldRam.Ds(list);
        var points = new OutlinePoint[Math.Max((int)room, 0)];
        var buffer = c.Bytes(listAt, points.Length * 4, "the point list");
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = new OutlinePoint(BitConverter.ToInt16(buffer, 4 * i), BitConverter.ToInt16(buffer, 4 * i + 2));
        }
        var made = shape switch
        {
            Shape.Edge => outlines.EdgePoints(A(0), A(1), A(2), A(3), A(4), A(5), points),
            Shape.Rectangle => outlines.RectangleOutline(A(0), A(1), A(2), A(3), A(4), A(5), points),
            Shape.FullRing => outlines.FullRingPoints(A(0), A(1), A(2), A(3), A(4), A(5), points, room),
            _ => outlines.RingPoints(A(0), A(1), A(2), A(3), A(4), A(5), A(6), A(7), points, room),
        };
        p.Cell("the point list", listAt, [.. points.SelectMany(q => BitConverter.GetBytes(q.X).Concat(BitConverter.GetBytes(q.Y)))]);
        var work = world.DistanceCells;
        p.Cell("the distance work 37B7:000B", Far.Image(0x37B7, 0xB), [.. BitConverter.GetBytes(work.AbsDx).Concat(BitConverter.GetBytes(work.AbsDy))]);
        p.Cell("the distance work 37B7:0011", Far.Image(0x37B7, 0x11), [.. BitConverter.GetBytes(work.SignX).Concat(BitConverter.GetBytes(work.SignY))]);
        p.Cell("the distance work 37B7:0017", Far.Image(0x37B7, 0x17), [.. BitConverter.GetBytes(work.SourceX).Concat(BitConverter.GetBytes(work.SourceY))]);
        if (shape == Shape.Ring)
        {
            var frame = c.State.Payload.GetProperty("stack_frame");
            p.Word("the room argument", frame.GetProperty("ss").GetInt32() * 16 + frame.GetProperty("entry_sp").GetInt32() + 4 + 2 * (listIndex + 1), room - made);
        }
        return made == c.ReturnedWord ? null : $"the count: the C# makes {made}, the original {c.ReturnedWord}";
    }

    // orig: sub_7F052 exe 0x76902 (EffectListOperations.SetCountdown): (owner, serial, value) far; the byte at +8 of the owner's effect record with the serial takes the value
    private static string? SetCountdown(WorldEntryCase c, Projection p)
    {
        var table = new EffectTable(c.Bytes(Far.Image(0x3BF6, 0x106), EffectTable.BlockSize + EffectTable.RecordSize, "the effect list"), c.Word(WorldRam.Ds(0x1E24), "the effect count DS:1E24"));
        EffectListOperations.SetCountdown(table, (short)c.Argument(0, far: true), (byte)c.Argument(1, far: true), (byte)c.Argument(2, far: true));
        p.Cell("the effect list", Far.Image(0x3BF6, 0x106), table.Bytes.ToArray());
        return null;
    }
}
