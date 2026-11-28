using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's object-opcode cases (oracle/contracts/object_opcodes, the maintainers' notes (not published)): the graph
/// collection, the node release, the item mover, the slot finder, Give and its creation loop. Every case file is bound to its
/// contract, value pool and the player's files by hash first; each complete case rebuilds the world from its projected cells
/// (<see cref="CreationCase"/>), repeats the call, and compares every projected cell, the return value at the contract's type and
/// every cell the C# does not model (which the original must have left unchanged).
/// </summary>
public sealed class ObjectOpcodeReplayTests(ITestOutputHelper output)
{
    private delegate CreationCase.Outcome Replay(CreationCase c);

    [Fact]
    public void StrictObjectOpcodeCasesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "object_opcodes");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(directory, "values.json")), library);
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))));
        var (failures, total) = (new List<string>(), new CaseRunner.Totals());
        foreach (var (function, name, replay) in Functions())
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", function + ".json")));
            if (CaseFiles.Verify(directory, function, fixture.RootElement, folder) is { } unbound)
            {
                failures.Add($"{function} {name}: {unbound}");
                continue;
            }
            var returnType = CaseFiles.ReturnType(directory, function);
            CaseRunner.Run(output, function, name, fixture.RootElement, failures, total,
                c => replay(new CreationCase(c, values, layout, resources, library) { ReturnType = returnType }));
        }
        output.WriteLine($"strict object opcodes: {total.Pass} pass, {total.Partial} partial, {total.Fail} fail, {total.Skipped} not replayable");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
        Assert.True(total.Pass + total.Partial >= 22, $"only {total.Pass + total.Partial} of 22 cases replayed");
    }

    private static IEnumerable<(string Function, string Name, Replay Run)> Functions()
    {
        yield return ("20ecd", "graph collection", c => c.Compare(c.Graphs.Collect(c.Int("handle"), Buffer(c, "graph_far"))));
        yield return ("211b1", "graph node release", NodeRelease);
        yield return ("2158c", "item mover", Move);
        yield return ("21869", "slot finder", SlotFinder);
        yield return ("6b143", "Give", Give);
        yield return ("6b39e", "item creation loop", CreationLoop);
    }

    /// <summary>The graph buffer a far-pointer argument names, as the original had it before the call; the C# works on it in place.</summary>
    private static byte[] Buffer(CreationCase c, string argument)
    {
        var start = CaseMemory.Linear(c.Ints(argument)[0]);
        var graph = c.Memory.Read(start, ObjectGraphs.BufferSize);
        c.ModelRegion(start, graph);
        return graph;
    }

    /// <summary>The contents list a graph buffer holds: its count is the first entry's parent byte, its root the first entry's property.</summary>
    private static ContentList List(byte[] graph) =>
        new(graph, ObjectGraphs.Node(graph, 0).Parent, (ushort)ObjectGraphs.Node(graph, 0).Property);

    internal static ObjectContents Contents(CreationCase c) => new(c.Store, c.FreeLists, c.Graphs, c.Slots);

    /// <summary>The world of the case with the contents and item factory it replays through.</summary>
    internal static GameWorld World(CreationCase c)
    {
        c.World.Contents = Contents(c);
        c.World.ItemFactory = new ActorFactory(c.Instantiator, c.Graphs, c.Store, c.Creation, NoReclaimer.Instance);
        return c.World;
    }

    private static CreationCase.Outcome NodeRelease(CreationCase c)
    {
        var graph = Buffer(c, "graph_far");
        var handlesAt = c.DataSegment + c.Int("handles_near");
        var handles = c.Memory.Read(handlesAt, 2 * ObjectGraphs.Entries);
        c.ModelRegion(handlesAt, handles);
        c.Graphs.Release(graph, c.Int("node"), System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(handles.AsSpan()));
        return c.Compare(null);
    }

    private static CreationCase.Outcome Move(CreationCase c)
    {
        var (source, holder) = (List(Buffer(c, "source_far")), List(Buffer(c, "destination_far")));
        return c.Compare(Contents(c).Move(source, c.Int("node"), c.Int("slot"), holder, c.Int("field"), c.Int("parent")) ? 1 : 0);
    }

    private static CreationCase.Outcome SlotFinder(CreationCase c)
    {
        var found = c.Slots.FreeSlot(Buffer(c, "graph_far"), c.Int("request"));
        c.Model("found_slot", () => (short)(found ?? -1), 2);
        return c.Compare(found is null ? 0 : 1);
    }

    private static CreationCase.Outcome Give(CreationCase c)
    {
        // the original resolves its source selector over the stack argument: the giver's handle is left in it
        var cursor = 0;
        var giver = c.Store.Next(ref cursor, c.Int("source"));
        c.ModelStackArgument("source", () => giver);
        return c.Compare(World(c).Give(c.Int("count"), c.Int("template"), c.Int("destination"), c.Int("source")));
    }

    private static CreationCase.Outcome CreationLoop(CreationCase c)
    {
        var (held, made) = (Buffer(c, "source_far"), Buffer(c, "destination_far"));
        return c.Compare(World(c).CreateItems(c.Int("destination"), c.Int("template"), c.Int("count"), c.Int("slot"), held, made));
    }
}
