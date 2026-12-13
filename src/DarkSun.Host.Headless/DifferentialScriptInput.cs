using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using DarkSun.Core.Scripting;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the script input wave (contracts/differential/script-input-v1, keys input1_*): the number dialogs, their opcode handlers, the
/// debug opcode Setvar and the machine's start and session. Each case builds a script machine whose variables, name slots and accumulator come from the
/// typed state, whose text window answers the case's prepared lines (the original's input dialog is answered by the same lines, fequiv_rt.c job command
/// fake) and whose library answers the master script with the case's end; it calls the product method and writes the exit state back.
/// </summary>
// Checks the input1_* entries (sub_74890 exe 0x6B500, sub_748C7 exe 0x6B537, sub_7490B exe 0x6B57B, sub_15A88 exe 0xAE88, sub_15DB8 exe 0xB1B8, sub_15DDD
// exe 0xB1DD, sub_168E0 exe 0xBCE0, sub_5DAA0 exe 0x52EB0, sub_73A18 exe 0x6A688); tests: DifferentialScriptInputTests
internal static class DifferentialScriptInput
{
    private const uint Segment = 0x8000;
    private const uint Accumulator = 0x3781_031B;
    private const int Answer = 80;
    private const int AnswerCount = 8;
    private const int NameCells = 0x0B00;
    private const int Code = 0x0C00;
    private const int ChunkNumber = 1;

    // the regions of segment 8000 the variables lie in: state name, offset, cell kind, cell size
    private static readonly (string Name, int Offset, CellKind Kind, int Size)[] Regions =
    [
        ("global_flags", 0x0400, CellKind.GlobalFlagByte, 1), ("global_words", 0x0480, CellKind.GlobalWord, 2), ("global_longs", 0x0620, CellKind.GlobalLong, 4),
        ("global_strings", 0x0680, CellKind.GlobalString, ScriptVariables.StringSize), ("local_flags", 0x0840, CellKind.LocalFlagByte, 1),
        ("local_words", 0x0850, CellKind.LocalWord, 2), ("local_longs", 0x08A0, CellKind.LocalLong, 4),
        ("local_strings", 0x08D0, CellKind.LocalString, ScriptVariables.StringSize),
    ];

    public static bool Supports(string key) => key.StartsWith("input1_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        var name = key[7..];
        if (name is "start" or "session")
        {
            return Boot(name, a, s);
        }
        var text = new AnswerText(Bytes(s, "answers"));
        var names = new CellNames(Bytes(s, "name_cells"), s.ContainsKey("money") ? (int)ReadNumber(s, "money") : null);
        var code = s.ContainsKey("code") ? Bytes(s, "code") : [];
        var machine = new ScriptMachine(new OneChunk(code), new ScriptHost(names, new UnportedScriptObjects(), text, new LoggedScriptWorld(_ => { }), () => 0));
        if (name.StartsWith("opcode_", StringComparison.Ordinal))
        {
            CheckMachine(s);
            machine.SetContext(ChunkNumber, s["ring"]!.AsArray()[(int)ReadNumber(s, "slot")]!.GetValue<int>(), ScriptMachine.Gpl);
        }
        LoadVariables(machine, s);
        switch (name)
        {
            case "read_big":
                machine.ReadBigNumber(Cell(ReadUInt(a, "cell")));
                break;
            case "read_number":
                machine.ReadNumber(Cell(ReadUInt(a, "cell")));
                break;
            case "read_money":
                machine.ReadMoney(Cell(ReadUInt(a, "cell")));
                break;
            case "opcode_read_big":
                machine.Invoke((byte)ScriptOpcode.ReadBigNumber);
                break;
            case "opcode_read_number":
                machine.Invoke((byte)ScriptOpcode.ReadNumber);
                break;
            case "opcode_read_money":
                machine.Invoke((byte)ScriptOpcode.ReadMoney);
                break;
            case "setvar":
                CheckPointers(s);
                text.Last = machine.SetStop;
                machine.Invoke((byte)ScriptOpcode.AssignVariable);
                s["stop"] = machine.Stopped ? 1 : 0;
                break;
            default:
                throw new NotSupportedException(key);
        }
        StoreVariables(machine, s);
        s["name_cells"] = Numbers(names.Cells);
        s["dialogs"] = text.Calls;
        if (name.StartsWith("opcode_", StringComparison.Ordinal))
        {
            var ring = s["ring"]!.AsArray();
            ring[(int)ReadNumber(s, "slot")] = machine.Ip;
        }
        return 0;
    }

    // the cell a far pointer of the fixture names: the accumulator or a place in one variable region
    private static ScriptCell Cell(uint pointer)
    {
        if (pointer == Accumulator)
        {
            return ScriptCell.Accumulator;
        }
        if (pointer >> 16 != Segment)
        {
            throw new InvalidDataException("The cell lies outside the fixture.");
        }
        var offset = (int)(pointer & 0xFFFF);
        foreach (var (_, start, kind, size) in Regions)
        {
            if (offset >= start && offset - start < RegionBytes(kind) && (offset - start) % size == 0)
            {
                return new ScriptCell(kind, (offset - start) / size);
            }
        }
        throw new InvalidDataException("The cell is not one of a variable region.");
    }

    private static int RegionBytes(CellKind kind) => kind switch
    {
        CellKind.GlobalFlagByte => ScriptVariables.GlobalFlagBytes,
        CellKind.GlobalWord => ScriptVariables.GlobalWordCount * 2,
        CellKind.GlobalLong => ScriptVariables.GlobalLongCount * 4,
        CellKind.LocalFlagByte => ScriptVariables.LocalFlagBytes,
        CellKind.LocalWord => ScriptVariables.LocalWordCount * 2,
        CellKind.LocalLong => ScriptVariables.LocalLongCount * 4,
        _ => ScriptVariables.StringCount * ScriptVariables.StringSize,
    };

    private static Span<byte> Storage(ScriptVariables v, CellKind kind) => kind switch
    {
        CellKind.GlobalFlagByte => v.GlobalFlags,
        CellKind.GlobalWord => MemoryMarshal.AsBytes(v.GlobalWords.AsSpan()),
        CellKind.GlobalLong => MemoryMarshal.AsBytes(v.GlobalLongs.AsSpan()),
        CellKind.GlobalString => v.GlobalStrings,
        CellKind.LocalFlagByte => v.LocalFlags,
        CellKind.LocalWord => MemoryMarshal.AsBytes(v.LocalWords.AsSpan()),
        CellKind.LocalLong => MemoryMarshal.AsBytes(v.LocalLongs.AsSpan()),
        _ => v.LocalStrings,
    };

    private static void LoadVariables(ScriptMachine machine, JsonObject s)
    {
        foreach (var (name, _, kind, _) in Regions.Where(r => s.ContainsKey(r.Name)))
        {
            Bytes(s, name).CopyTo(Storage(machine.Variables, kind));
        }
        if (s.ContainsKey("accumulator"))
        {
            machine.Memory.Accumulator = (int)ReadNumber(s, "accumulator");
        }
    }

    private static void StoreVariables(ScriptMachine machine, JsonObject s)
    {
        foreach (var (name, _, kind, _) in Regions.Where(r => s.ContainsKey(r.Name)))
        {
            s[name] = Numbers(Storage(machine.Variables, kind).ToArray());
        }
        if (s.ContainsKey("accumulator"))
        {
            s["accumulator"] = machine.Memory.Accumulator;
        }
    }

    // the VM's pointers name the fixture's regions and name cells, the arena its code at chunk offset 0
    private static void CheckMachine(JsonObject s)
    {
        CheckPointers(s);
        var table = s["names"]!.AsArray().Select(x => x!.GetValue<uint>()).ToArray();
        if (!table.Select((p, i) => p == (Segment << 16 | (uint)(NameCells + 4 * i))).All(x => x) || ReadUInt(s, "arena") != (Segment << 16 | Code)
            || ReadNumber(s, "chunk_offset") != 0 || ReadUInt(s, "capacity") < 0x100)
        {
            throw new InvalidDataException("The machine's cells do not name the fixture.");
        }
    }

    private static void CheckPointers(JsonObject s)
    {
        var pointers = s["pointers"]!.AsArray().Select(x => x!.GetValue<uint>()).ToArray();
        // 3781:032F.. holds the local strings, longs, words and flags, then the global strings, longs, words and flags
        for (var i = 0; i < pointers.Length; i++)
        {
            if (pointers[i] != (Segment << 16 | (uint)Regions[^(i + 1)].Offset))
            {
                throw new InvalidDataException("The variable pointers do not name the fixture.");
            }
        }
    }

    // the machine's start (sub_5DAA0) and session (sub_73A18)
    private static long Boot(string name, JsonObject a, JsonObject s)
    {
        var after = ReadShort(s, "in_script_after");
        var library = new MasterLibrary(after == 1 ? (byte)0x31 : (byte)0x26);
        var machine = new ScriptMachine(library, new ScriptHost(new CellNames(new byte[60], null), new UnportedScriptObjects(), new AnswerText([]),
            new LoggedScriptWorld(_ => { }), () => 0));
        var boot = new ScriptBoot(machine) { Gate = ReadShort(s, "gate") };
        library.Started = () => library.Table = boot.Triggers;
        LoadVariables(machine, s);
        if (ReadNumber(s, "alloc_error") != 0 || ReadUInt(s, "arena_setup") != 2)
        {
            throw new InvalidDataException("The start's allocations fail.");
        }
        long result;
        if (name == "start")
        {
            result = boot.Initialize((int)ReadNumber(a, "count"), (int)ReadNumber(a, "arena"));
        }
        else
        {
            boot.SessionResult = ReadShort(s, "session");
            result = boot.Session();
            s["session"] = boot.SessionResult;
        }
        s["gate"] = boot.Gate;
        StoreVariables(machine, s);
        if (library.Table is { } table)
        {
            // the pool's links, node by node (the other bytes are the allocator's, which the product's new table does not hold)
            var pool = Bytes(s, "pool");
            for (var node = 0; node < table.Pool.Length / TriggerTableNodeSize; node++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(pool.AsSpan(node * TriggerTableNodeSize + 11), (short)table.Next(node));
            }
            s["pool"] = Numbers(pool);
            s["free_head"] = table.FreeHead;
            s["arena_size"] = boot.ArenaSize;
        }
        if (library.Runs.Count > 0)
        {
            s["in_script"] = machine.InScript;
            var (chunk, type) = library.Runs[0];
            s["master_runs"] = Numbers([library.Runs.Count, chunk, (machine.Ip - 1) & 0xFFFF, type]);
        }
        return result;
    }

    private const int TriggerTableNodeSize = 13;

    private static JsonNode Numbers(IEnumerable<int> values) => new JsonArray(values.Select(v => (JsonNode)v).ToArray());

    private static JsonNode Numbers(byte[] values) => Numbers(values.Select(v => (int)v));

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    // the player's typed lines: the n-th ask answers line min(n, 7), the text up to its terminator; the last line asked calls Last
    private sealed class AnswerText(byte[] answers) : IScriptText
    {
        public int Calls { get; private set; }

        public Action? Last { get; set; }

        public byte[] ReadLine()
        {
            var index = Math.Min(Calls++, AnswerCount - 1);
            if (index == AnswerCount - 1)
            {
                Last?.Invoke();
            }
            var line = answers.AsSpan(index * Answer, Answer);
            var end = line.IndexOf((byte)0);
            return (end < 0 ? line : line[..end]).ToArray();
        }

        public void Print(ReadOnlySpan<byte> text, int mode) => throw new InvalidOperationException("No text is printed.");

        public void PrintValue(int value, int mode) => throw new InvalidOperationException("No text is printed.");

        public void NewLine() => throw new InvalidOperationException("No text is printed.");

        public void Continue() => throw new InvalidOperationException("No text is printed.");

        public int YesNo() => throw new InvalidOperationException("No question is asked.");

        public void ShowPicture(int picture) => throw new InvalidOperationException("No picture is shown.");

        public void ClearPicture() => throw new InvalidOperationException("No picture is shown.");

        public void MenuLine(int line, ReadOnlySpan<byte> text) => throw new InvalidOperationException("No menu is shown.");

        public int MenuChoice() => throw new InvalidOperationException("No menu is shown.");
    }

    // the name slots' cells (4 bytes each, 2 used by the word slots); the money slot 0x2A is the money cell when the case has one
    private sealed class CellNames(byte[] cells, int? money) : IScriptNames
    {
        private int? _money = money;

        public byte[] Cells => cells;

        public int Read(int slot)
        {
            if (slot == ScriptNameSlot.Money && _money is { } value)
            {
                return value;
            }
            var at = cells.AsSpan(4 * (slot - ScriptNameSlot.First));
            return ScriptNameSlot.IsLong(slot) ? BinaryPrimitives.ReadInt32LittleEndian(at) : BinaryPrimitives.ReadInt16LittleEndian(at);
        }

        public void Write(int slot, int value)
        {
            if (slot == ScriptNameSlot.Money && _money is not null)
            {
                throw new InvalidDataException("The money is not written here.");
            }
            var at = cells.AsSpan(4 * (slot - ScriptNameSlot.First));
            if (ScriptNameSlot.IsLong(slot))
            {
                BinaryPrimitives.WriteInt32LittleEndian(at, value);
            }
            else
            {
                BinaryPrimitives.WriteInt16LittleEndian(at, (short)value);
            }
        }
    }

    // the opcode handlers' chunk: the fixture's code
    private sealed class OneChunk(byte[] code) : IScriptLibrary
    {
        public byte[]? Load(int chunk, int type) => chunk == ChunkNumber && type == ScriptMachine.Gpl ? code : null;
    }

    // the master script: every byte the case's end (ExitScript, or an unassigned opcode that ends the run with the in-script word -1)
    private sealed class MasterLibrary(byte end) : IScriptLibrary
    {
        public List<(int Chunk, int Type)> Runs { get; } = [];

        public Action? Started { get; set; }

        public Core.World.TriggerTable? Table { get; set; }

        public byte[]? Load(int chunk, int type)
        {
            Runs.Add((chunk, type));
            Started?.Invoke();
            return Enumerable.Repeat(end, 0x10000).ToArray();
        }
    }
}
