using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's world function cases for the object opcodes that change the screen
/// (oracle/contracts/object_opcodes/world, the maintainers' notes (not published)): Award with an experience increase and ReadText
/// accepting a typed line. Each is a whole-world projection with the engine cells around it. The part that belongs to the function
/// itself is compared cell by cell; what the original changed besides, because frames ran or the party panel was redrawn, is
/// reported by name and reason as not replayed: it is neither counted as a pass nor hidden.
/// </summary>
public sealed class ObjectWorldFunctionReplayTests(ITestOutputHelper output)
{
    /// <summary>The load segment of the oracle's runtime: an image location (segment, offset) is at (load + segment) * 16 + offset.</summary>
    // orig: the maintainers' notes (not published) locations; the accumulator's far pointer in the case (3F91:031B) checks it
    private const int LoadSegment = 0x0810;
    private const int ImageSegment = 14209;
    private const byte InputStringOpcode = 0x42;

    private sealed record Outcome(List<string> Differences, List<string> Unmodelled, List<string> FrameTime)
    {
        public bool Passes => Differences.Count == 0 && Unmodelled.Count == 0 && FrameTime.Count == 0;
    }

    [Fact]
    public void WorldFunctionCasesReplayWhatBelongsToTheFunction()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var library = new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF"))));
        var layout = library.ReadObjectLayout();
        var root = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "object_opcodes");
        var directory = Path.Combine(root, "world");
        var pool = FixtureValues.Pool(Path.Combine(directory, "values.json"));
        var values = new FixtureValues(pool, library);
        using var strictIndex = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "index.json")));
        var failures = new List<string>();
        var (pass, partial, fail) = (0, 0, 0);
        foreach (var (function, name) in new[] { ("6b817", "Award"), ("0b17a", "ReadText") })
        {
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", function + ".json")));
            var unbound = WorldFunctionCase.Verify(directory, function, document.RootElement, folder, out _)
                ?? CaseFiles.GameBinding(strictIndex.RootElement, folder);
            if (unbound is not null)
            {
                failures.Add($"{function} {name}: {unbound}");
                continue;
            }
            foreach (var c in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                var world = new WorldFunctionCase(c, values);
                var id = $"{function} {name} case {world.Id}";
                if (!world.Complete)
                {
                    output.WriteLine($"{id}: not replayable, the capture is incomplete");
                    continue;
                }
                Outcome outcome;
                try
                {
                    outcome = function == "6b817" ? Award(world, layout) : ReadText(world, library, pool);
                }
                catch (NotReplayable e)
                {
                    output.WriteLine($"{id}: not replayable: {e.Message}");
                    continue;
                }
                if (outcome.Differences.Count > 0)
                {
                    fail++;
                    failures.Add($"{id}: {string.Join("; ", outcome.Differences.Take(8))}");
                    continue;
                }
                if (outcome.Passes)
                {
                    pass++;
                    continue;
                }
                partial++;
                output.WriteLine($"{id}: the function's own cells agree.");
                if (outcome.FrameTime.Count > 0)
                {
                    output.WriteLine($"  not replayable under v1 (frames ran while the dialog was open; the v2 protocol's frame-scheduled input " +
                        $"addresses them): {outcome.FrameTime.Count} cells: {string.Join(", ", outcome.FrameTime.Take(6))}...");
                }
                if (outcome.Unmodelled.Count > 0)
                {
                    output.WriteLine($"  the original also changed {outcome.Unmodelled.Count} cells the C# has no counterpart for: " +
                        string.Join(", ", outcome.Unmodelled.Take(12)) + (outcome.Unmodelled.Count > 12 ? ", ..." : ""));
                }
            }
        }
        output.WriteLine($"world function cases: {pass} pass, {partial} partial (the function's own cells agree), {fail} fail");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(pass + partial == 2, $"{pass + partial} of 2 world cases replayed");
    }

    // --- Award ------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The experience part of Award (sub_74BA7): the character's experience and high-water words must be the original's. Anything
    /// else the original changed (the party panel redraw of far 4312:0057 reaches the character and combat records and the
    /// generator) is reported as unmodelled.
    /// </summary>
    private static Outcome Award(WorldFunctionCase c, ObjectLayout layout)
    {
        var outcome = new Outcome([], [], []);
        var catalog = c.Values.Bytes(c.Input, "object_catalog");
        var pools = new byte[]?[ObjectLayout.Kinds];
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            pools[kind - 1] = c.Values.Bytes(c.Input, $"pool_{kind}");
        }
        var before = pools.Select(p => p!.ToArray()).ToArray();
        var store = new ObjectStore(layout, catalog, pools);
        var registers = new WorldRegisters();
        var actors = new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]);
        var visible = new VisibleObjects(new byte[VisibleObjects.Capacity * VisibleObjects.RecordSize]);
        var resolver = new OrderSlotResolver(store, actors, new OrderTable(), new CatalogFreeLists(store), visible, registers, NoEffectReferences.Instance);
        var world = new GameWorld(store, actors, registers, new TriggerTable(0), new NoWorld(), resolver);
        var (actor, points) = (c.Case.GetProperty("provenance").GetProperty("controlled_arguments").GetProperty("actor").GetInt32(),
            c.Case.GetProperty("provenance").GetProperty("controlled_arguments").GetProperty("points").GetInt32());
        world.AwardExperience(actor, points);
        // the experience and high-water words of every character record are the function's own
        var (experience, mark) = (layout.Offset(ObjectKind.Character, 41), layout.Offset(ObjectKind.Character, 42));
        var stride = layout.Stride(ObjectKind.Character);
        for (var kind = 1; kind <= ObjectLayout.Kinds; kind++)
        {
            var (ours, original, input) = (pools[kind - 1]!, c.After($"pool_{kind}").Select(x => (byte)x).ToArray(), before[kind - 1]);
            for (var at = 0; at < original.Length; at++)
            {
                if (ours[at] == original[at])
                {
                    continue;
                }
                var owned = kind == (int)ObjectKind.Character && (at % stride is var field) && (field >= experience && field < experience + 4 || field >= mark && field < mark + 4);
                var cell = $"pool_{kind} record {at / layout.Stride((ObjectKind)kind)} byte {at % layout.Stride((ObjectKind)kind)}";
                if (ours[at] == input[at] && !owned)
                {
                    outcome.Unmodelled.Add(cell);
                }
                else
                {
                    outcome.Differences.Add($"{cell} = {ours[at]} (original {original[at]}, before {input[at]})");
                }
            }
        }
        // cells outside the pools that the original changed: the generator and the engine's own variables
        outcome.Unmodelled.AddRange(c.ChangedState.Where(n => !n.StartsWith("pool_", StringComparison.Ordinal)));
        outcome.Unmodelled.AddRange(c.ChangedAuxiliary.Where(n => !n.StartsWith("record_", StringComparison.Ordinal)));
        // the typed record cells are views of the pools compared above
        return Compact(outcome);
    }

    // --- ReadText ------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The handler through the script machine in the captured state, the typed line the case's timed keys spelled: the machine's
    /// own cells and the destination string must be the original's. The animation fields the frames changed while the dialog was
    /// open, and the engine cells of the dialog, are not the opcode's.
    /// </summary>
    private static Outcome ReadText(WorldFunctionCase c, ScriptLibrary library, Dictionary<string, JsonElement> pool)
    {
        var outcome = new Outcome([], [], []);
        var before = c.MergedBefore();
        var after = c.MergedAfter();
        var line = TypedLine(c.Case.GetProperty("provenance").GetProperty("timed_input").GetProperty("events"));
        var map = MemoryMap(c, before);
        using var shell = JsonDocument.Parse("{\"script_chunks\":[],\"memory_map\":" + JsonSerializer.Serialize(
            map.Select(m => new { name = m.Name, linear = m.Linear, size = m.Size })) + "}");
        var state = new VmReplayState(shell.RootElement, pool, library);
        var names = new CapturedNames(state, before);
        var machine = new ScriptMachine(library, new ScriptHost(names, new NoObjects(), new LineText(line), new NoWorld(),
            () => throw new NotSupportedException("rand")));
        if (state.Hydrate(machine, before) is { } why)
        {
            outcome.Differences.Add($"cannot place the machine in the captured state: {why}");
            return outcome;
        }
        machine.Invoke(InputStringOpcode);
        outcome.Differences.AddRange(state.Compare(machine, names, after, _ => true));
        foreach (var name in c.ChangedState.Concat(c.ChangedAuxiliary))
        {
            if (VmReplayState.IsMachineCell(name))
            {
                continue;
            }
            if (name.StartsWith("actor_", StringComparison.Ordinal) && name.EndsWith("_animation", StringComparison.Ordinal))
            {
                outcome.FrameTime.Add(name);
            }
            else
            {
                outcome.Unmodelled.Add(name);
            }
        }
        return Compact(outcome);
    }

    /// <summary>The cells the machine's pointers name, from the case's own pointer table: (name, linear address, size).</summary>
    private static List<(string Name, int Linear, int Size)> MemoryMap(WorldFunctionCase c, JsonElement merged)
    {
        var image = (LoadSegment + ImageSegment) * 16;
        var fields = c.Case.GetProperty("auxiliary_fields").EnumerateArray().ToDictionary(f => f.GetProperty("name").GetString()!);
        var pointers = c.Values.Ints(merged, "variable_pointers");
        var tablePointer = fields["variable_pointers"].GetProperty("location").GetProperty("offset").GetInt32();
        var map = new List<(string, int, int)>
        {
            ("accumulator", image + fields["accumulator"].GetProperty("location").GetProperty("offset").GetInt32(), 4),
            ("string_buffer", FixtureValues.Linear(c.Values.Ints(merged, "string_buffer_pointer")[0]), 300),
        };
        foreach (var f in fields.Values.Where(f => f.GetProperty("location").GetProperty("base").GetString() == "image_far"))
        {
            var width = f.GetProperty("type").GetString() switch { "u8" or "i8" => 1, "i16" or "u16" => 2, _ => 4 };
            var slot = (f.GetProperty("location").GetProperty("pointer_offset").GetInt32() - tablePointer) / 4;
            if (slot < 0 || slot >= pointers.Length)
            {
                continue;
            }
            map.Add((f.GetProperty("name").GetString()!, FixtureValues.Linear(pointers[slot]), f.GetProperty("count").GetInt32() * width));
        }
        // the captured session's accumulator address is the one the load segment predicts
        if (!c.Values.Ints(merged, "parameter_frames").Skip(8).Take(3).All(p => FixtureValues.Linear(p) == map[0].Item2))
        {
            throw new NotReplayable("the load segment does not reproduce the captured accumulator address");
        }
        return map;
    }

    /// <summary>The line the case's timed keys type: key scan codes (set 1) of letters and digits, up to Enter.</summary>
    private static byte[] TypedLine(JsonElement events)
    {
        const string rows = "qwertyuiop....asdfghjkl;....zxcvbnm";
        var line = new List<byte>();
        foreach (var e in events.EnumerateArray().Select(e => e.GetString()!.Split(' ')))
        {
            var scan = Convert.ToInt32(e[2], 16);
            if (scan == 0x1C)
            {
                break;
            }
            line.Add(scan switch
            {
                >= 0x10 and <= 0x19 => (byte)rows[scan - 0x10],
                >= 0x1E and <= 0x26 => (byte)rows[scan - 0x1E + 14],
                >= 0x2C and <= 0x32 => (byte)rows[scan - 0x2C + 28],
                0x39 => (byte)' ',
                _ => throw new NotReplayable($"the key {scan:X2} is not a letter this replay knows"),
            });
        }
        return [.. line];
    }

    private static Outcome Compact(Outcome outcome) =>
        new(outcome.Differences, [.. outcome.Unmodelled.Distinct()], [.. outcome.FrameTime.Distinct()]);

    /// <summary>A text window that answers ReadText with a given line.</summary>
    private sealed class LineText(byte[] line) : IScriptText
    {
        public byte[] ReadLine() => line;

        public void Print(ReadOnlySpan<byte> text, int mode) => throw new NotSupportedException();

        public void PrintValue(int value, int mode) => throw new NotSupportedException();

        public void NewLine() => throw new NotSupportedException();

        public void Continue() => throw new NotSupportedException();

        public int YesNo() => throw new NotSupportedException();

        public void ShowPicture(int picture) => throw new NotSupportedException();

        public void ClearPicture() => throw new NotSupportedException();

        public void MenuLine(int line, ReadOnlySpan<byte> text) => throw new NotSupportedException();

        public int MenuChoice() => throw new NotSupportedException();
    }
}
