using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;

namespace DarkSun.Replay.Tests;

/// <summary>
/// One captured call's state (the maintainers' notes (not published), oracle/contracts): puts a <see cref="ScriptMachine"/> in the
/// captured entry state of the script VM and compares the machine's whole modelled state with the captured exit state.
/// Shared by the script VM and the world replays.
/// </summary>
internal sealed class VmReplayState
{
    /// <summary>Original cells the C# machine has no counterpart for (loader cache, scratch, pointers); not compared.</summary>
    private static readonly HashSet<string> NotModelled =
    [
        "name_pointers", "chunk_offset", "chunk_type", "chunk_id", "cache_types", "cache_chunks", "cache_ends",
        "cache_starts", "cache_ages", "compare_values_pointer", "string_buffer_pointer", "arena_pointer",
        "string_result_pointer", "arena_capacity", "operand_tag_value", "destination_index", "destination_kind",
        "variable_pointers", "state_gate", "resolver_index", "random_state",
    ];

    private readonly JsonElement _case;
    private readonly FixtureValues _values;
    private readonly List<(string Name, int Linear, int Size)> _map;
    private readonly ScriptLibrary _library;

    public VmReplayState(JsonElement c, Dictionary<string, JsonElement> pool, ScriptLibrary library)
    {
        (_case, _library) = (c, library);
        _values = new FixtureValues(pool, library);
        _map = [.. c.GetProperty("memory_map").EnumerateArray()
            .Select(m => (m.GetProperty("name").GetString()!, m.GetProperty("linear").GetInt32(), m.GetProperty("size").GetInt32()))];
    }

    /// <returns>why the player's script chunks are not the captured ones, or null when they are</returns>
    public string? ChunkMismatch()
    {
        foreach (var chunk in _case.GetProperty("script_chunks").EnumerateArray())
        {
            var bytes = _library.Load(chunk.GetProperty("chunk").GetInt32(), chunk.GetProperty("type").GetInt32());
            if (bytes is null || Convert.ToHexStringLower(SHA256.HashData(bytes)) != chunk.GetProperty("sha256").GetString())
            {
                return "unsupported: the player's script chunk differs from the captured one";
            }
        }
        return null;
    }

    public string? Hydrate(ScriptMachine machine, JsonElement s)
    {
        var memory = machine.Memory;
        var v = memory.Variables;
        Bytes(s, "global_flags").CopyTo(v.GlobalFlags, 0);
        Bytes(s, "local_flags").CopyTo(v.LocalFlags, 0);
        Bytes(s, "global_strings").CopyTo(v.GlobalStrings, 0);
        Bytes(s, "local_strings").CopyTo(v.LocalStrings, 0);
        Bytes(s, "string_buffer").CopyTo(memory.StringBuffer, 0);
        Array.Copy(Ints(s, "global_words").Select(x => (short)x).ToArray(), v.GlobalWords, v.GlobalWords.Length);
        Array.Copy(Ints(s, "local_words").Select(x => (short)x).ToArray(), v.LocalWords, v.LocalWords.Length);
        Array.Copy(Ints(s, "global_longs").Select(x => (int)x).ToArray(), v.GlobalLongs, v.GlobalLongs.Length);
        Array.Copy(Ints(s, "local_longs").Select(x => (int)x).ToArray(), v.LocalLongs, v.LocalLongs.Length);
        memory.Accumulator = Int(s, "accumulator");
        memory.LocalsChanged = Int(s, "storage_dirty") == 1;
        var cells = Ints(s, "parameter_cells").Select(Cell).ToArray();
        var frames = Ints(s, "parameter_frames");
        var resultCell = Cell(Int(s, "result_cell"));
        if (cells.Concat([resultCell]).FirstOrDefault(c => c.Why is not null).Why is { } bad)
        {
            return bad;
        }
        var depth = Int(s, "parameter_depth");
        var state = new ScriptMachineState
        {
            IpRing = [.. Ints(s, "ip_ring").Select(x => (int)x)],
            Slot = Int(s, "ip_slot"),
            SavedIfDepths = [.. Ints(s, "saved_if_depths").Select(x => (int)x)],
            SavedCompareDepths = [.. Ints(s, "saved_compare_depths").Select(x => (int)x)],
            IfDepth = Int(s, "if_depth"),
            CompareDepth = Int(s, "compare_depth"),
            IfTruth = [.. Bytes(s, "if_truth").Take(ScriptMachine.MaxIfDepth)],
            CaseMatched = [.. Bytes(s, "case_matched").Take(ScriptMachine.MaxCompareDepth).Select(b => b == 1)],
            CompareValues = [.. Ints(s, "compare_values").Select(x => (int)x)],
            ContextChunks = [.. Ints(s, "context_chunks").Select(x => (int)x)],
            ContextTypes = [.. Ints(s, "context_types").Select(x => (int)x)],
            ContextDepth = Int(s, "context_depth"),
            Parameters = [.. Ints(s, "parameters").Select(x => (int)x)],
            ParameterCells = [.. cells.Select(c => c.Cell)],
            ParameterFrames = [.. Enumerable.Range(0, depth).Select(f => (
                frames.Skip(16 * f).Take(8).Select(x => (int)x).ToArray(),
                frames.Skip(16 * f + 8).Take(8).Select(p => Cell(p).Cell).ToArray()))],
            ResultCell = resultCell.Cell,
            Stopped = Int(s, "stop") == 1,
            InScript = Int(s, "in_script"),
            Traced = Int(s, "trace") == 1,
            LastOpcode = (byte)Int(s, "last_opcode"),
            ZeroFollowsString = Int(s, "zero_follows_string") == 1,
            LockDoor = Int(s, "run_flag") == 1,
            ActiveChunk = Int(s, "active_chunk"),
            ActiveType = Int(s, "active_type"),
        };
        if (state.ActiveChunk == 0 || state.ActiveType is not (ScriptMachine.Gpl or ScriptMachine.Mas))
        {
            return "no active chunk";
        }
        machine.Import(state);
        return null;
    }

    public List<string> Compare(ScriptMachine machine, IScriptNames names, JsonElement expected, Func<string, bool>? handledElsewhere = null)
    {
        var actual = machine.Export();
        var memory = machine.Memory;
        var v = memory.Variables;
        var differences = new List<string>();
        void Check(string field, IEnumerable<long> mine)
        {
            var theirs = Ints(expected, field);
            var ours = mine.ToArray();
            var n = Math.Min(theirs.Length, ours.Length);
            for (var i = 0; i < n; i++)
            {
                if (theirs[i] != ours[i])
                {
                    differences.Add($"{field}[{i}] = {ours[i]} (original {theirs[i]})");
                    return;
                }
            }
        }
        Check("accumulator", [memory.Accumulator]);
        Check("global_flags", v.GlobalFlags.Select(x => (long)x));
        Check("local_flags", v.LocalFlags.Select(x => (long)x));
        Check("global_words", v.GlobalWords.Select(x => (long)x));
        Check("local_words", v.LocalWords.Select(x => (long)x));
        Check("global_longs", v.GlobalLongs.Select(x => (long)x));
        Check("local_longs", v.LocalLongs.Select(x => (long)x));
        Check("global_strings", v.GlobalStrings.Select(x => (long)x));
        Check("local_strings", v.LocalStrings.Select(x => (long)x));
        Check("string_buffer", memory.StringBuffer.Select(x => (long)x));
        Check("storage_dirty", [memory.LocalsChanged ? 1 : 0]);
        Check("ip_ring", actual.IpRing.Select(x => (long)x));
        Check("ip_slot", [actual.Slot]);
        Check("saved_if_depths", actual.SavedIfDepths.Select(x => (long)x));
        Check("saved_compare_depths", actual.SavedCompareDepths.Select(x => (long)x));
        Check("if_depth", [actual.IfDepth]);
        Check("compare_depth", [actual.CompareDepth]);
        Check("if_truth", actual.IfTruth.Select(x => (long)x));
        Check("case_matched", actual.CaseMatched.Select(x => x ? 1L : 0L));
        Check("compare_values", actual.CompareValues.Select(x => (long)x));
        Check("context_chunks", actual.ContextChunks.Select(x => (long)x));
        Check("context_types", actual.ContextTypes.Select(x => (long)x));
        Check("context_depth", [actual.ContextDepth]);
        Check("parameters", actual.Parameters.Select(x => (long)x));
        Check("parameter_depth", [actual.ParameterFrames.Count]);
        Check("stop", [actual.Stopped ? 1 : 0]);
        Check("in_script", [actual.InScript]);
        Check("trace", [actual.Traced ? 1 : 0]);
        Check("last_opcode", [actual.LastOpcode]);
        Check("zero_follows_string", [actual.ZeroFollowsString ? 1 : 0]);
        Check("run_flag", [actual.LockDoor ? 1 : 0]);
        Check("active_chunk", [actual.ActiveChunk]);
        Check("active_type", [actual.ActiveType]);
        foreach (var slot in Enumerable.Range(0x20, 13))
        {
            Check($"name_{slot:x2}", [names.Read(slot)]);
        }
        CheckCells("parameter_cells", Ints(expected, "parameter_cells"), actual.ParameterCells, differences);
        CheckCells("result_cell", Ints(expected, "result_cell"), [actual.ResultCell], differences);
        var frames = Ints(expected, "parameter_frames");
        for (var f = 0; f < actual.ParameterFrames.Count; f++)
        {
            var (values, cells) = actual.ParameterFrames[f];
            // the frames are captured as unsigned 32-bit words
            if (!frames.Skip(16 * f).Take(8).SequenceEqual(values.Select(x => (long)(uint)x)))
            {
                differences.Add($"parameter_frames[{f}] values differ");
            }
            CheckCells($"parameter_frames[{f}] cells", [.. frames.Skip(16 * f + 8).Take(8)], cells, differences);
        }
        foreach (var field in expected.EnumerateObject().Select(p => p.Name))
        {
            if (!NotModelled.Contains(field) && !Compared.Contains(field) && handledElsewhere?.Invoke(field) != true)
            {
                differences.Add($"{field} is not compared");
            }
        }
        return differences;
    }

    /// <summary>Whether <see cref="Compare"/> checks the cell (the machine's own state); a world replay compares the others itself.</summary>
    public static bool IsMachineCell(string name) => Compared.Contains(name);

    private static readonly HashSet<string> Compared =
    [
        "accumulator", "global_flags", "local_flags", "global_words", "local_words", "global_longs", "local_longs",
        "global_strings", "local_strings", "string_buffer", "storage_dirty", "ip_ring", "ip_slot", "saved_if_depths",
        "saved_compare_depths", "if_depth", "compare_depth", "if_truth", "case_matched", "compare_values",
        "context_chunks", "context_types", "context_depth", "parameters", "parameter_depth", "stop", "in_script",
        "trace", "last_opcode", "zero_follows_string", "run_flag", "active_chunk", "active_type", "parameter_cells",
        "result_cell", "parameter_frames", "parameter_cells", "name_20", "name_21", "name_22", "name_23", "name_24",
        "name_25", "name_26", "name_27", "name_28", "name_29", "name_2a", "name_2b", "name_2c", "kind", "index", "value",
    ];

    private void CheckCells(string field, long[] theirs, ScriptCell[] ours, List<string> differences)
    {
        for (var i = 0; i < Math.Min(theirs.Length, ours.Length); i++)
        {
            // a null far pointer means no cell was ever set: nothing to compare
            if (theirs[i] != 0 && Cell(theirs[i]) is var (cell, why) && (why is not null || cell != ours[i]))
            {
                differences.Add($"{field}[{i}] = {ours[i]} (original {why ?? cell.ToString()})");
                return;
            }
        }
    }

    /// <summary>A far pointer as the cell it points to.</summary>
    public (ScriptCell Cell, string? Why) Cell(long far)
    {
        if (far == 0)
        {
            return (default, null);
        }
        var linear = FixtureValues.Linear(far);
        foreach (var (name, start, size) in _map)
        {
            if (linear < start || linear >= start + size)
            {
                continue;
            }
            var at = linear - start;
            (CellKind Kind, int Unit)? kind = name switch
            {
                "accumulator" => (CellKind.Accumulator, 4),
                "global_flags" => (CellKind.GlobalFlagByte, 1),
                "local_flags" => (CellKind.LocalFlagByte, 1),
                "global_words" => (CellKind.GlobalWord, 2),
                "local_words" => (CellKind.LocalWord, 2),
                "global_longs" => (CellKind.GlobalLong, 4),
                "local_longs" => (CellKind.LocalLong, 4),
                "global_strings" => (CellKind.GlobalString, ScriptVariables.StringSize),
                "local_strings" => (CellKind.LocalString, ScriptVariables.StringSize),
                "string_buffer" => (CellKind.StringBuffer, 1),
                _ when name.StartsWith("name_", StringComparison.Ordinal) => (CellKind.Name, size),
                _ => null,
            };
            if (kind is not { } k)
            {
                return (default, $"a cell in {name}");
            }
            if (at % k.Unit != 0)
            {
                return (default, $"the middle of {name} (+{at})");
            }
            var index = k.Kind == CellKind.Name ? Convert.ToInt32(name[5..], 16) : at / k.Unit;
            return (new ScriptCell(k.Kind, index), null);
        }
        return (default, $"pointer {far:X8} outside the mapped cells");
    }

    public long[] Ints(JsonElement state, string field) => _values.Ints(state, field);

    public int Int(JsonElement state, string field) => _values.Int(state, field);

    public byte[] Bytes(JsonElement state, string field) => _values.Bytes(state, field);
}

/// <summary>The name slots, from the captured cells (names 0x29 and 0x2A are 32-bit).</summary>
internal sealed class CapturedNames : IScriptNames
{
    private readonly Dictionary<int, int> _slots = [];

    public CapturedNames(VmReplayState c, JsonElement input)
    {
        foreach (var slot in Enumerable.Range(0x20, 13))
        {
            _slots[slot] = c.Int(input, $"name_{slot:x2}");
        }
    }

    public int Read(int slot) => _slots[slot];

    public void Write(int slot, int value) => _slots[slot] = value;
}

internal sealed class NoObjects : IScriptObjects
{
    public int Find(int id) => throw new NotSupportedException("objects are outside the VM fixtures");
    public int Read(int obj, ReadOnlySpan<byte> fields) => throw new NotSupportedException("objects are outside the VM fixtures");
    public void Write(int obj, ReadOnlySpan<byte> fields, int value) => throw new NotSupportedException("objects are outside the VM fixtures");
    public byte[] NameString(int obj) => throw new NotSupportedException("objects are outside the VM fixtures");
    public byte FieldType(int field) => throw new NotSupportedException("objects are outside the VM fixtures");
    public int Search(DarkSun.Core.Objects.ObjectSearchQuery query) => throw new NotSupportedException("objects are outside the VM fixtures");
    public int NextWithExternalId(int start, int id) => throw new NotSupportedException("objects are outside the VM fixtures");
    public byte[] InlineText(int address) => throw new NotSupportedException("objects are outside the VM fixtures");
}

internal sealed class NoText : IScriptText
{
    public void Print(ReadOnlySpan<byte> text, int mode) => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void PrintValue(int value, int mode) => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void NewLine() => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void Continue() => throw new NotSupportedException("the text window is outside the VM fixtures");
    public int YesNo() => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void ShowPicture(int picture) => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void ClearPicture() => throw new NotSupportedException("the text window is outside the VM fixtures");
    public void MenuLine(int line, ReadOnlySpan<byte> text) => throw new NotSupportedException("the text window is outside the VM fixtures");
    public int MenuChoice() => throw new NotSupportedException("the text window is outside the VM fixtures");
}

internal class NoWorld : IScriptWorld
{
    public virtual int Request(int kind, int target, int a, int b) => throw Outside();
    public virtual int GetRange(int source, int selector) => throw Outside();
    public virtual void RegisterTrigger(TriggerList list, TriggerRegistration trigger) => throw Outside();
    public void BindEventTile(int selector) => throw Outside();
    public int NextPartyMember(int previous) => throw Outside();
    public void ClearVisibility(int selector) => throw Outside();
    public virtual void WriteOrderScript(OrderScriptPacket packet, OrderScriptMode mode, int extra, byte flags) => throw Outside();
    public int Clone(int template, int count, int tileX, int tileY, int placementClass, int search) => throw Outside();
    public void PassTime(int amount) => throw Outside();
    public virtual void IssueOrder(int selector, int kind, int first, int second) => throw Outside();
    public int ReadOrderKind(int slot) => throw Outside();
    public int? Teleport(int selector, int region, int tileX, int tileY, int search) => throw Outside();
    public int TeleportParty(int region, int tileX, int tileY) => throw Outside();
    public void Sound(int sound) => throw Outside();
    public void Music(int music) => throw Outside();
    public void Fight() => throw Outside();
    public int LineOfSight(int source, int selector, int radius) => throw Outside();
    public int RecordedStatus(int id) => throw Outside();
    public void AwardExperience(int actor, int amount) => throw Outside();
    public int Give(int count, int item, int receiver, int giver) => throw Outside();
    public int NextThing(int container, int previous) => throw Outside();

    /// <summary>The service the machine called that the fixtures do not provide (named, so a refusal says which).</summary>
    private static NotSupportedException Outside([System.Runtime.CompilerServices.CallerMemberName] string service = "") =>
        new($"the world is outside the VM fixtures ({service})");
}
