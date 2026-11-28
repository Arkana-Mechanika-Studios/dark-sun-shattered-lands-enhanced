using DarkSun.Core.Objects;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The Objects functions of the recorded function entries, the object-search routines of the executable's object module: the word read at a record offset
/// (sub_1846B exe 0xD86B), the search stack's push (sub_18896 exe 0xDC96), the reference-slot setter (sub_18628 exe 0xDA28), the collection over a record range (sub_185A4 exe
/// 0xD9A4), the graph walk (sub_1866B exe 0xDA6B) and the accumulator (sub_18904 exe 0xDD04). Each captured call is loaded into an <see cref="ObjectStore"/> from the entry's typed
/// cells (<see cref="ObjectsEntryCase"/>), run through the ported method and compared with the original's exit: the return value, the result array or stack cells it fills and the
/// latches every access leaves (the catalog's reference entry, DS:42C8, DS:42D0, 377C:0005).
/// </summary>
public sealed class ObjectsBatches1617ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(ObjectsEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0xD86B] = ReadWordAt,
        [0xDC96] = Push,
        [0xDA28] = SetReference,
        [0xD9A4] = CollectValues,
        [0xDA6B] = CollectGraph,
        [0xDD04] = Accumulate,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Objects" && f.Batch is "cr17-entry-batch16" or "cr17-entry-batch17" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheSixObjectsFunctionsOfBatches16And17WithFourStatesEach()
    {
        var objects = Index.Functions.Where(f => f.Batch is "cr17-entry-batch16" or "cr17-entry-batch17" && f.Subsystem == "Objects").ToList();
        Assert.Equal([0xD86B, 0xD9A4, 0xDA28, 0xDA6B, 0xDC96, 0xDD04], objects.Select(f => f.FileOffset).Order());
        Assert.All(objects, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AnObjectsCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        if (!ObjectsEntryCase.HasLayout)
        {
            output.WriteLine("not replayed: no game folder (the object layout comes from GPLDATA.GFF)");
            return;
        }
        var (projection, difference) = Run(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new ObjectsEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongResultOrLatchIsReportedAsADifference()
    {
        var (accumulate, missing) = Index.Open("sub_18904", "b17-f00dd04-state04");
        var (word, _) = Index.Open("sub_1846B", "b16-f00d86b-state00");
        if (accumulate is null || word is null || !ObjectsEntryCase.HasLayout)
        {
            output.WriteLine("not replayed: " + (missing ?? "no game folder"));
            return;
        }
        // the first result (the minimum) one off in the original's exit
        var resultsAt = new WorldEntryCase(accumulate).Argument(2, far: true);
        var bytes = (byte[])accumulate.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(resultsAt)]++;
        Assert.Contains("the results differ", Run(accumulate.With(exit: accumulate.Exit.WithBytes(bytes))).Difference);
        // the last field's address one off
        bytes = (byte[])word.Exit.Bytes.Clone();
        bytes[WorldRam.Ds(0x42C8)]++;
        Assert.Contains("the last field DS:42C8", Run(word.With(exit: word.Exit.WithBytes(bytes))).Difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    private static long Dword(WorldEntryCase c, int index) => (long)(uint)c.Argument(index, far: true) | (long)(uint)c.Argument(index + 1, far: true) << 16;

    // orig: sub_1846B exe 0xD86B (ObjectStore.ReadWordAt): (handle, byte offset) far; the word at the record's offset, whatever field lives there; a missing object sets the error -2 and reads 0
    private static string? ReadWordAt(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        var got = (short)store.ReadWordAt((short)c.Cells.Argument(0, far: true), c.Cells.Argument(1, far: true));
        return c.Latches(p, store) ?? Returned("AX", c.State.ReturnedEax & 0xFFFF, (ushort)got);
    }

    // orig: sub_18896 exe 0xDC96 (ObjectGraph.Stack.Push): (handle, stack near, field, tag) far; the stack record is a count word at +0, then 32 words of handles at +2, fields at +0x42 and
    // tags at +0x82, and (for the reference handle DS:5378) the catalog entry saved at +0xC2 + 3 * count; the count rises unless it is 31, which sets the overflow flag DS:01D9
    private static string? Push(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        var stackAt = WorldRam.Ds(c.Cells.Argument(1, far: true));
        var held = c.Cells.Word(stackAt, "the stack count");
        if (held != 0)
        {
            return $"the stack holds {held} entries at the call; the C# stack starts empty";
        }
        var (obj, field, tag) = ((short)c.Cells.Argument(0, far: true), c.Cells.Argument(2, far: true), c.Cells.Argument(3, far: true));
        var stack = new ObjectGraph.Stack(store);
        stack.Push(obj, field, tag);
        var (pushed, pushedField, pushedTag) = stack.At(0);
        p.Word("the stack count", stackAt, stack.Count);
        p.Word("the pushed handle", stackAt + 2, pushed);
        p.Word("the pushed field", stackAt + 0x42, pushedField);
        p.Word("the pushed tag", stackAt + 0x82, pushedTag);
        if (obj == c.Cells.Word(WorldRam.Ds(0x5378), "the reference handle DS:5378"))
        {
            c.Observed(p, "the saved reference entry", stackAt + 0xC2, store.Catalog.Slice(obj * 3, 3).ToArray());
        }
        p.Word("the overflow flag DS:01D9", WorldRam.Ds(0x1D9), store.TraversalOverflowed ? 1 : 0);
        return null;
    }

    // orig: sub_18628 exe 0xDA28 (ObjectStore.SetEntry on the reference handle DS:5378): (index word, high word, kind byte) far; the catalog entry of the reference handle becomes
    // (kind, index); the answer is the handle
    private static string? SetReference(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        var handle = c.Cells.Word(WorldRam.Ds(0x5378), "the reference handle DS:5378");
        store.SetEntry(handle, (ObjectKind)(byte)c.Cells.Argument(2, far: true), (short)c.Cells.Argument(0, far: true));
        return c.Latches(p, store) ?? Returned("AX", c.State.ReturnedEax & 0xFFFF, handle);
    }

    /// <summary>The query the routines at exe 0xD9A4 / 0xDA6B take apart: the path words behind the near pointer (up to four, zero where not observed), the mode, the test and the comparison.</summary>
    private static ObjectSearchQuery Query(ObjectsEntryCase c, int pathPointer, int mode, int test, long comparison)
    {
        var path = c.Sparse(WorldRam.Ds(pathPointer), 8);
        return new ObjectSearchQuery(0, 0, 0, [.. Enumerable.Range(0, 4).Select(i => BitConverter.ToUInt16(path, 2 * i))], mode, (byte)test, (int)comparison);
    }

    // orig: sub_185A4 exe 0xD9A4 (ObjectSearch.CollectValues): (handle, path near, from, to, test, mode, comparison dword) far; the seven results start from the template at DS:01DB
    // (99999999, then zeros); the answer is the chosen result as a dword
    private static string? CollectValues(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        var query = Query(c, c.Cells.Argument(1, far: true), (short)c.Cells.Argument(5, far: true), c.Cells.Argument(4, far: true), (int)Dword(c.Cells, 6));
        var got = new ObjectSearch(store).CollectValues((short)c.Cells.Argument(0, far: true), c.Cells.Argument(2, far: true), c.Cells.Argument(3, far: true), query);
        return c.Latches(p, store) ?? Returned("EAX", c.State.ReturnedEax, (uint)got);
    }

    // orig: sub_1866B exe 0xDA6B (ObjectSearch.CollectGraph): (handle, path near, results near, comparison dword, mode) far; the walk reads the query's field of the object and of every
    // object it leads to and folds each into the seven results at the near pointer (a dword array in the caller's frame)
    private static string? CollectGraph(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        var resultsAt = WorldRam.Ds(c.Cells.Argument(2, far: true));
        var results = Results(c, resultsAt);
        var query = Query(c, c.Cells.Argument(1, far: true), (short)c.Cells.Argument(5, far: true), 0, (int)Dword(c.Cells, 3));
        new ObjectSearch(store).CollectGraph((short)c.Cells.Argument(0, far: true), query, results);
        return ResultsAndLatches(c, p, store, resultsAt, results);
    }

    // orig: sub_18904 exe 0xDD04 (ObjectSearch.Accumulate): (value dword, results near, comparison dword) far; nothing when the error word DS:42D0 is set; else minimum, maximum, sum, count
    // and the three comparison flags
    private static string? Accumulate(ObjectsEntryCase c, Projection p)
    {
        var store = c.Store();
        store.LastError = c.Cells.Signed(WorldRam.Ds(0x42D0), "the error word DS:42D0");
        var resultsAt = WorldRam.Ds(c.Cells.Argument(2, far: true));
        var results = Results(c, resultsAt);
        new ObjectSearch(store).Accumulate((int)Dword(c.Cells, 0), results, (int)Dword(c.Cells, 3));
        return ResultsAndLatches(c, p, store, resultsAt, results);
    }

    /// <summary>The seven result dwords of the caller's frame (zero where the entry did not observe them).</summary>
    private static int[] Results(ObjectsEntryCase c, int at)
    {
        var bytes = c.Sparse(at, 28);
        return [.. Enumerable.Range(0, 7).Select(i => BitConverter.ToInt32(bytes, 4 * i))];
    }

    private static string? ResultsAndLatches(ObjectsEntryCase c, Projection p, ObjectStore store, int at, int[] results)
    {
        c.Observed(p, "the results", at, [.. results.SelectMany(BitConverter.GetBytes)]);
        return c.Latches(p, store);
    }
}
