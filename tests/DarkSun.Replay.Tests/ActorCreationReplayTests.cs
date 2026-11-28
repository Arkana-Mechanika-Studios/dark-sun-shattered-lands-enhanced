using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's captured actor-creation services (oracle/contracts/actor_creation, the maintainers' notes (not published)):
/// the item allocator, pool selection and record copy, the RDFF reader, the object graph collection and release, the animation
/// cache, the actor record builder and the visible placement. Each complete case rebuilds the world from its projected cells
/// (<see cref="CreationCase"/>), repeats the call, and compares every projected cell. A cell the C# does not model must be
/// unchanged by the original too; a case where only such cells differ is reported as partial (never counted as a pass), and one
/// that needs what the C# does not have is reported as not replayable with its reason.
/// </summary>
public sealed class ActorCreationReplayTests(ITestOutputHelper output)
{
    private sealed class NotReplayable(string reason) : Exception(reason);

    private delegate CreationCase.Outcome Replay(CreationCase c);

    [Fact]
    public void LowerServicesReplayToTheOriginalsState()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var directory = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "actor_creation");
        var values = new FixtureValues(FixtureValues.Pool(Path.Combine(directory, "values.json")), library);
        var resources = new GameResources(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "SEGOBJEX.GFF"))));
        var failures = new List<string>();
        var passes = new Dictionary<string, int>();
        foreach (var (function, name, replay) in Services())
        {
            using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", function + ".json")));
            var (pass, partial, fail, skipped) = (0, 0, 0, 0);
            foreach (var c in fixture.RootElement.GetProperty("cases").EnumerateArray())
            {
                var id = $"{function} {name} case {c.GetProperty("id").GetString()}";
                if (!c.GetProperty("complete").GetBoolean())
                {
                    skipped++;
                    output.WriteLine($"{id}: not replayable, the capture is incomplete (status {c.GetProperty("status").GetString()})");
                    continue;
                }
                try
                {
                    var outcome = replay(new CreationCase(c, values, layout, resources, library));
                    if (outcome.Differences.Count > 0)
                    {
                        fail++;
                        failures.Add($"{id}: {string.Join("; ", outcome.Differences.Take(8))}");
                    }
                    else if (outcome.Unmodelled.Count > 0)
                    {
                        partial++;
                        output.WriteLine($"{id}: the modelled cells agree; the original also changed {outcome.Unmodelled.Count} cells the C# has no " +
                            $"counterpart for: {string.Join(", ", outcome.Unmodelled.Take(8))}");
                    }
                    else
                    {
                        pass++;
                    }
                }
                catch (NotReplayable e)
                {
                    skipped++;
                    output.WriteLine($"{id}: not replayable: {e.Message}");
                }
                catch (Exception e) when (e is ScriptUnsupportedException or ScriptFatalException)
                {
                    fail++;
                    failures.Add($"{id}: the C# stopped: {e.Message}");
                }
            }
            output.WriteLine($"{function} {name}: {pass} pass, {partial} partial (modelled cells agree), {fail} fail, {skipped} not replayable");
            passes[function] = pass;
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(30)));
    }

    private static IEnumerable<(string Function, string Name, Replay Run)> Services()
    {
        yield return ("68000", "RDFF instantiation", RdffInstantiation);
        yield return ("24d30", "animation cache acquire", c => c.Compare(c.Cache.Acquire((ushort)c.Int("resource"), (short)c.Int("slot"))));
        yield return ("24ef7", "animation cache release", c =>
        {
            c.Cache.Release((short)c.Int("slot"));
            return c.Compare(null);
        });
        yield return ("255e2", "animation binding", c =>
        {
            c.Binding.Bind(c.Int("actor"), (ushort)c.Int("resource"), (byte)c.Int("command"), (byte)c.Int("flags"));
            return c.Compare(null);
        });
        yield return ("243a3", "actor initialization", c =>
        {
            c.Builder.Initialize(c.Memory.Read(CaseMemory.Linear(c.Ints("objf_far")[0]), 18), c.ActorAt(c.Ints("actor_far")[0]), c.Int("visible_index"));
            return c.Compare(null);
        });
        yield return ("24487", "actor record builder", c =>
            c.Compare(c.Builder.Build(c.Int("template"), c.Int("visible_index"), c.Int("handle"), c.Int("placement_class"), c.Int("flags"))));
        yield return ("2388a", "actor creation", c =>
            c.Compare(c.Creation.Create(c.Int("template"), c.Int("handle"), c.Int("pixel_x"), c.Int("pixel_y"), c.Int("z"),
                c.Int("placement_class"), c.Int("flags"))));
        yield return ("1fea6", "item allocator", ItemAllocator);
        yield return ("2196c", "pool selection", PoolSelection);
        yield return ("68732", "record copy", RecordCopy);
        yield return ("20ecd", "graph collection", GraphCollection);
        yield return ("21134", "graph free", GraphFree);
        yield return ("21176", "graph release", GraphRelease);
        yield return ("211b1", "graph node release", GraphNodeRelease);
    }

    /// <summary>sub_2AAA6: pop the item free list.</summary>
    private static CreationCase.Outcome ItemAllocator(CreationCase c) => c.Compare(c.Pools.PopItem());

    /// <summary>sub_2C56C: choose the pool slot for a record.</summary>
    private static CreationCase.Outcome PoolSelection(CreationCase c)
    {
        var source = c.Memory.Read(CaseMemory.Linear(c.Ints("source_far")[0]), 71);
        return c.Compare(c.Pools.Select(c.Int("requested_slot"), c.Int("priority"), c.Int("kind"), source));
    }

    /// <summary>sub_71CA2: copy one record of a resource into a new slot.</summary>
    private static CreationCase.Outcome RecordCopy(CreationCase c)
    {
        var header = CaseMemory.Linear(c.Ints("header_far")[0]);
        var size = BitConverter.ToUInt16(c.Memory.Read(header + 8, 2));
        var buffer = c.Memory.Read(header, RdffHeader.Size + size);
        c.ModelRegion(header, buffer);
        var copied = c.Pools.Copy(buffer.AsSpan(RdffHeader.Size), new RdffHeader(buffer.AsSpan(0, RdffHeader.Size)), c.Int("handle"),
            c.Int("requested_slot"));
        return c.Compare(copied ? c.Ints("source_far")[0] : 0);
    }

    /// <summary>sub_2BACD: collect the graph of an object into entries.</summary>
    private static CreationCase.Outcome GraphCollection(CreationCase c)
    {
        var (start, graph) = Graph(c);
        return c.Compare(c.Graphs.Collect(c.Int("handle"), graph));
    }

    /// <summary>sub_2BD34: collect and free the graph of an object.</summary>
    private static CreationCase.Outcome GraphFree(CreationCase c)
    {
        c.Graphs.Free(c.Int("handle"));
        return c.Compare(null);
    }

    /// <summary>sub_2BD76: resolve the graph's handles and release it from an entry.</summary>
    private static CreationCase.Outcome GraphRelease(CreationCase c)
    {
        var (_, graph) = Graph(c);
        c.Graphs.Release(graph, c.Int("start_node"));
        return c.Compare(null);
    }

    /// <summary>sub_2BDB1: release one entry and what hangs below it, with the handle map the caller built.</summary>
    private static CreationCase.Outcome GraphNodeRelease(CreationCase c)
    {
        var (_, graph) = Graph(c);
        var handlesAt = c.DataSegment + c.Int("handles_near");
        var handles = c.Memory.Read(handlesAt, 2 * ObjectGraphs.Entries);
        c.ModelRegion(handlesAt, handles);
        c.Graphs.Release(graph, c.Int("node"), System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(handles.AsSpan()));
        return c.Compare(null);
    }

    /// <summary>The graph buffer the case points at, as the original left it before the call.</summary>
    private static (int Start, byte[] Graph) Graph(CreationCase c)
    {
        var start = CaseMemory.Linear(c.Ints("graph_far")[0]);
        var graph = c.Memory.Read(start, ObjectGraphs.BufferSize);
        c.ModelRegion(start, graph);
        return (start, graph);
    }

    /// <summary>sub_71570: build the records of a resource under a handle.</summary>
    private static CreationCase.Outcome RdffInstantiation(CreationCase c) =>
        c.Compare(c.Instantiator.Instantiate(c.Int("handle"), c.Int("resource"), c.Int("priority")));
}
