using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content.Scripting;
using DarkSun.Core.Scripting;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The script VM's cells in a recorded-entry bundle, as the typed fields the C# machine is hydrated from: the address -> field map is the layout of
/// oracle/contracts/script_vm (the recorded sessions / script-VM field names with their segment and offset, or the far pointer cell that holds
/// their address), relocated by the executable's load segment. The bundle becomes a case of the existing script-VM replay
/// (<see cref="ScriptVmReplayTests.Case"/>), so the machine is put in the state and compared by the same <see cref="VmReplayState"/>.
/// Nothing is read outside the observed ranges: a field that is not wholly observed in the entry or the exit RAM refuses the case.
/// </summary>
internal sealed class VmEntryCase
{
    private sealed record Field(string Name, string Type, int Count, string Base, int Segment, int Offset, int PointerOffset)
    {
        public int Width => Type[1..] switch { "8" => 1, "16" => 2, _ => 4 };
        public bool Signed => Type[0] == 'i';
        public int Size => Count * Width;
    }

    private static readonly Lazy<IReadOnlyList<Field>> Layout = new(() =>
    {
        var path = Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "script_vm", "0a890.json");
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        return [.. json.RootElement.GetProperty("fields").EnumerateArray().Select(f =>
        {
            var at = f.GetProperty("location");
            return new Field(f.GetProperty("name").GetString()!, f.GetProperty("type").GetString()!, f.GetProperty("count").GetInt32(),
                at.GetProperty("base").GetString()!, at.GetProperty("segment").GetInt32(),
                at.TryGetProperty("offset", out var o) ? o.GetInt32() : 0, at.TryGetProperty("pointer_offset", out var p) ? p.GetInt32() : 0);
        })];
    });

    /// <summary>The runtime address of a field in one RAM image (the far pointer cells are read from it).</summary>
    private static int Locate(Field f, EntryRam ram) => f.Base == "image"
        ? Far.Image(f.Segment, f.Offset)
        : Far.Linear(ram.Integer(Far.Image(f.Segment, f.PointerOffset), 4, false, $"{f.Name}'s pointer"));

    public JsonElement Case { get; private init; }
    public Dictionary<string, JsonElement> Pool { get; private init; } = [];

    /// <summary>The call's stack words after the return address (the functions of recorded-entry batch 2 are near calls of 0 to 4 words).</summary>
    public IReadOnlyList<long> Arguments { get; private init; } = [];

    /// <summary>The use-with packet (3781:00F4..00FC) the original left, for sub_175B5 exe 0xC9B5; empty for every other function.</summary>
    public byte[] Packet { get; private init; } = [];

    /// <summary>The runtime address of the packet and its length.</summary>
    public static readonly int PacketAt = Far.Image(0x3781, 0xF4);
    public const int PacketSize = 9;

    /// <summary>The order-script packet vm_build_trigger (exe 0xC94A) leaves at 3781:00FD for VisibleTrigger / HiddenTrigger / NoOrdersList: entry, chunk, selector (words) and the master-script byte.</summary>
    public static readonly int OrderPacketAt = Far.Image(0x3781, 0xFD);
    public const int OrderPacketSize = 7;

    /// <summary>
    /// Cells a function changes that belong to another subsystem's state and have no field here: named so the case is replayed on the machine's own cells
    /// and the world-side effect is reported, not dropped. The objects' search leaves the last field address and the last error (ObjectStore.LastField,
    /// ObjectStore.LastError) when a selector is resolved; the VM loader does not hydrate the object pools those are addresses into.
    /// </summary>
    private static readonly Dictionary<int, (string Name, int Linear, int Size)[]> ClassifiedCells = new()
    {
        [0xACA5] = [("objects_last_field (DS:42C8)", Far.Image(0x4356, 0x42C8), 4), ("objects_last_error (DS:42D0)", Far.Image(0x4356, 0x42D0), 2)],
    };

    /// <summary>
    /// The latches every object search leaves (377C:0005 the last field type, DS:42C8 the last field address, DS:42D0 the last error) and the cells of
    /// the order table that actor_issue_order (exe 0x1F86A) writes; the fixtures run the VM's half of an opcode and not the world service it calls, so
    /// these are the world's (batches 9 and 10).
    /// </summary>
    private static readonly (string Name, int Linear, int Size)[] ObjectLatches =
    [
        ("objects_last_type (377C:0005)", Far.Image(0x377C, 5), 1), ("objects_last_field (DS:42C8)", Far.Image(0x4356, 0x42C8), 4), ("objects_last_error (DS:42D0)", Far.Image(0x4356, 0x42D0), 2),
        // the temporary catalog entry a reference read overwrites (handle 520 = ObjectStore.ReferenceHandle, 3972:0C36 + 520 * 3)
        ("catalog_reference_entry (3972:124E)", Far.Image(0x3972, 0x124E), 6),
    ];

    private static readonly (string Name, int Linear, int Size)[] OrderServiceCells =
    [
        ("order_records (3972:08A6, 48 x 19)", Far.Image(0x3972, 0x08A6), 48 * 19), ("order_headers (DS:4C4E, 48 x 6)", Far.Image(0x4356, 0x4C4E), 48 * 6),
        ("object_search_cursor (DS:4283)", Far.Image(0x4356, 0x4283), 2),
    ];

    private static IReadOnlyList<(string Name, int Linear, int Size)>? WorldCells(int function) => function switch
    {
        0xA962 or 0xB5B9 or 0xA436 or 0xA45A or 0xA639 or 0xD052 or 0xA327 or 0xA385 => ObjectLatches,
        // NextHeldItem (batch 19): the object latches, and the pair of words sub_2C6BE keeps between asks (the cursor and the container it was walking; GameWorld.ThingState)
        0xABDA => [.. ObjectLatches, ("setthing_cursor (3972:0331)", Far.Image(0x3972, 0x0331), 2), ("setthing_container (DS:4D6E)", Far.Image(0x4356, 0x4D6E), 2)],
        0xBC42 => [.. ObjectLatches, ("random seed (DS:4122)", Far.Image(0x4356, 0x4122), 4)],
        0xB776 => [.. ObjectLatches, .. OrderServiceCells],
        // batch 20: Fetch writes the order record and its header (actor_issue_order); Award writes the character pool (DS:1661 -> 775D4, 20 x 71 bytes), checked by Batch20Checks
        0xAB8E => OrderServiceCells,
        0xA8BC => [("character_pool (DS:1661)", 0x775D4, 20 * 71)],
        // Follow with an actor found: also the cells around the order table that the search and the active list touch
        0xAD44 => [.. ObjectLatches, .. OrderServiceCells, ("name_slots (3781:036B)", 0x3FC7B, 0x10), ("order_prefix (3972:088A)", Far.Image(0x3972, 0x088A), 28),
            ("catalog_header (3972:0C23)", Far.Image(0x3972, 0x0C23), 19), ("active_list (DS:4D68)", Far.Image(0x4356, 0x4D68), 6), ("4B858", 0x4B858, 4), ("7E8D8", 0x7E8D8, 1)],
        _ => null,
    };

    private static readonly Dictionary<int, int> ArgumentWords = new()
    {
        [0x99D5] = 1,   // vm_push_ip(ip)
        [0xC246] = 4,   // vm_store(kind, index, value dword)
        [0xC58D] = 1,   // vm_peek_at(ahead)
        [0xC9B5] = 2,   // the far pointer to the parameter array
        [0xCB2F] = 1,   // vm_set_ip(ip)
        [0xD57A] = 1,   // vm_get_params(count)
        [0xD13B] = 1,   // sub_17D3B(byte)
        [0x9871] = 4,   // vm_execute(chunk, entry, type, depth as a signed char in a word)
        [0x9AC3] = 3,   // vm_set_context(chunk, ip, type)
        [0x9BC8] = 2,   // vm_load_chunk(chunk, type)
        [0xA45A] = 1,   // sub_1505A(percent flag)
        [0xD052] = 2,   // sub_17C52(source, selector)
    };

    /// <summary>Functions that read no script byte: a state of them need not have captured one.</summary>
    private static readonly HashSet<int> NoScriptBytes = [0xBE38, 0x98C9, 0x99D5, 0x9A60, 0xAB7E, 0xB7D5, 0xC246, 0xC9B5, 0xCB2F, 0x9AC3, 0x9B54, 0x9BC8, 0xD5D8, 0xD622, 0xBE1C, 0xBCAD];

    /// <summary>The fields the original wrote that the C# machine has no counterpart for (the producer's transient cells).</summary>
    public IReadOnlyList<string> WritesWithoutHome { get; private init; } = [];

    /// <summary>Why the case cannot be replayed (the player's chunk differs, or a field was not captured), or null.</summary>
    public string? Refusal { get; private init; }

    /// <param name="homes">cells outside the machine that another typed model of the case holds and compares (the trigger table, ...): a write to one is
    /// attributed to it instead of refused</param>
    public static VmEntryCase Build(EntryState state, ScriptLibrary library, IEnumerable<(string Name, int Linear, int Size)>? homes = null)
    {
        var fields = Layout.Value;
        var pool = new Dictionary<string, JsonElement>();
        var input = new Dictionary<string, object>();
        var expected = new Dictionary<string, object>();
        var map = new List<object>();
        var ranges = new List<(string Name, int Linear, int Size)>();
        var refusal = (string?)null;
        ranges.AddRange(homes ?? []);
        foreach (var f in fields)
        {
            try
            {
                var atIn = Locate(f, state.Entry);
                var atOut = Locate(f, state.Exit);
                if (atIn != atOut)
                {
                    throw new UnobservedEntryException($"{f.Name} moved between entry and exit");
                }
                input[f.Name] = Value(state.Entry, f, atIn, "in:" + f.Name, pool);
                expected[f.Name] = Value(state.Exit, f, atOut, "out:" + f.Name, pool);
                map.Add(new { name = f.Name, linear = atIn, size = f.Size });
                ranges.Add((f.Name, atIn, f.Size));
            }
            catch (UnobservedEntryException e)
            {
                refusal ??= $"unsupported: the loader needs {f.Name}: {e.Message}";
            }
        }
        string? chunkWhy = null;
        object[] chunks = [];
        if (refusal is null)
        {
            (chunks, chunkWhy) = Chunks(state, library, input, pool, !NoScriptBytes.Contains(state.FileOffset) && state.FileOffset != 0xD13B);
        }
        refusal ??= chunkWhy is null ? null : "unsupported: " + chunkWhy;
        long[] args = [];
        byte[] packet = [];
        if (refusal is null)
        {
            try
            {
                var stack = state.Payload.GetProperty("stack_frame");
                var top = stack.GetProperty("ss").GetInt32() * 16 + stack.GetProperty("entry_sp").GetInt32();
                args = [.. Enumerable.Range(0, ArgumentWords.GetValueOrDefault(state.FileOffset))
                    .Select(i => state.Entry.Integer(top + 2 + 2 * i, 2, false, $"stack word {i + 1}"))];
                if (state.FileOffset == 0xC9B5)
                {
                    // the pointer is the VM's parameter array (3781:00B4), which the machine hydrates as `parameters`
                    var parameters = fields.Single(f => f.Name == "parameters");
                    if (Far.Linear(args[0] | args[1] << 16) != Locate(parameters, state.Entry))
                    {
                        refusal = "unsupported: the packet source is not the VM parameter array";
                    }
                    packet = state.Exit.Read(PacketAt, PacketSize, "the trigger packet at exit");
                    ranges.Add(("trigger_packet", PacketAt, PacketSize));
                }
                if (state.FileOffset == 0xACA5)
                {
                    packet = state.Exit.Read(OrderPacketAt, OrderPacketSize, "the order packet at exit");
                    ranges.Add(("order_packet", OrderPacketAt, OrderPacketSize));
                }
            }
            catch (UnobservedEntryException e)
            {
                refusal = "unsupported: " + e.Message;
            }
        }
        var effects = new List<string>();
        var unhomed = new List<string>();
        foreach (var (linear, before, after) in state.Writes())
        {
            for (var i = 0; i < after.Length; i++)
            {
                var owner = ranges.FirstOrDefault(r => r.Linear <= linear + i && linear + i < r.Linear + r.Size);
                if (owner.Name is null && (ClassifiedCells.GetValueOrDefault(state.FileOffset) ?? WorldCells(state.FileOffset)) is { } classified
                    && classified.FirstOrDefault(c => c.Linear <= linear + i && linear + i < c.Linear + c.Size).Name is { } classifiedName)
                {
                    effects.Add(classifiedName);
                }
                else if (owner.Name is null)
                {
                    // a store of the byte the cell already held (a producer's no-op write: the original stores its own value back) leaves the
                    // state as it was, so there is nothing to compare; a store that changes a cell the loader has no field for would be a silent
                    // hole in the comparison: refuse loudly, naming every such cell
                    if (before[i] != after[i])
                    {
                        unhomed.Add($"{linear + i:X5} ({before[i]:X2} to {after[i]:X2})");
                    }
                }
                else
                {
                    effects.Add(owner.Name);
                }
            }
        }
        if (unhomed.Count > 0)
        {
            refusal ??= $"unsupported: the original changed {string.Join(", ", unhomed.Take(12))}{(unhomed.Count > 12 ? ", ..." : "")}, which no field of the loader covers";
        }
        // vm_latch_byte (0xBE85) returns the byte in AL; the other functions here return nothing defined
        object? returned = state.FileOffset switch
        {
            0xBE85 or 0xC58D => state.ReturnedEax & 0xFF,       // AL
            0xC5D7 or 0xC566 => state.ReturnedEax & 0xFFFF,     // AX
            0xD052 => state.ReturnedEax & 0xFF,                 // AL
            _ => null,
        };
        var c = new
        {
            id = state.Id,
            input,
            expected = new { state = expected, return_value = returned, calls = Array.Empty<object>(), file_effects = Array.Empty<object>() },
            memory_map = map,
            script_chunks = chunks,
            random_draws = Draws(state),
            complete = true,
        };
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(c));
        return new VmEntryCase
        {
            Case = doc.RootElement.Clone(),
            Pool = pool,
            Arguments = args,
            Packet = packet,
            Refusal = refusal,
            WritesWithoutHome = [.. effects.Distinct().Where(n => !VmReplayState.IsMachineCell(n) && !n.StartsWith("name_", StringComparison.Ordinal)
                && !n.StartsWith("trigger_", StringComparison.Ordinal)).Order()],
        };
    }

    /// <summary>
    /// The rand() results the original consumed: the seed DS:4122 at entry advances once per draw (seed * 0x015A4E35 + 1), so the number of draws is the count of
    /// steps that reaches the exit seed, and each draw is the high word of the new seed with its top bit clear (both seeds are captured, nothing is supplied).
    /// </summary>
    private static int[] Draws(EntryState state)
    {
        var at = Far.Image(0x4356, 0x4122);
        if (!state.Entry.Covers(at, 4) || !state.Exit.Covers(at, 4))
        {
            return [];
        }
        var seed = (uint)state.Entry.Integer(at, 4, false, "the random seed");
        var exit = (uint)state.Exit.Integer(at, 4, false, "the random seed at exit");
        var draws = new List<int>();
        for (var i = 0; i < 16 && seed != exit; i++)
        {
            seed = unchecked(seed * 0x015A4E35u + 1u);
            draws.Add((int)((seed >> 16) & 0x7FFF));
        }
        return seed == exit ? [.. draws] : [];
    }

    private static object Value(EntryRam ram, Field f, int at, string key, Dictionary<string, JsonElement> pool)
    {
        if (f.Count == 1)
        {
            return ram.Integer(at, f.Width, f.Signed, f.Name);
        }
        var set = new List<long[]>();
        for (var i = 0; i < f.Count; i++)
        {
            var v = ram.Integer(at + i * f.Width, f.Width, f.Signed, f.Name);
            if (v != 0)
            {
                set.Add([i, v]);
            }
        }
        pool[key] = JsonSerializer.SerializeToElement(new { kind = "array", length = f.Count, @default = 0, set });
        return new Dictionary<string, string> { ["value"] = key };
    }

    /// <summary>
    /// The active chunk from the player's scripts, accepted only when every captured byte of it in the arena is the player's byte: the
    /// arena slice of the chunk is found through the cache arrays (start, end, chunk, type) and the arena pointer.
    /// </summary>
    private static (object[] Chunks, string? Why) Chunks(EntryState state, ScriptLibrary library, Dictionary<string, object> input, Dictionary<string, JsonElement> pool, bool needBytes)
    {
        var chunk = Convert.ToInt32(input["active_chunk"]);
        var type = Convert.ToInt32(input["active_type"]);
        var bytes = library.Load(chunk, type);
        if (bytes is null)
        {
            return ([], $"the player's scripts have no chunk {type}:{chunk}");
        }
        long At(string name, int i) => pool["in:" + name].GetProperty("set").EnumerateArray().FirstOrDefault(s => s[0].GetInt32() == i) is { ValueKind: JsonValueKind.Array } s ? s[1].GetInt64() : 0;
        var arena = Far.Linear(Convert.ToInt64(input["arena_pointer"]));
        for (var i = 0; i < 16; i++)
        {
            if (At("cache_chunks", i) != chunk || At("cache_types", i) != type)
            {
                continue;
            }
            var (start, end) = ((int)At("cache_starts", i), (int)At("cache_ends", i));
            var expected = bytes.Append(ScriptCode.ExitScript).ToArray();
            if (end - start != expected.Length)
            {
                return ([], $"the cached chunk {type}:{chunk} is {end - start} bytes, the player's is {expected.Length} with its sentinel");
            }
            var compared = 0;
            for (var k = 0; k < expected.Length; k++)
            {
                if (!state.Entry.Covers(arena + start + k, 1))
                {
                    continue;
                }
                compared++;
                if (state.Entry.Bytes[arena + start + k] != expected[k])
                {
                    return ([], $"the player's script chunk {type}:{chunk} differs from the captured one at byte {k}");
                }
            }
            // vm_advance_ip reads no script byte, so a state of it has none captured; the chunk is then taken from the cache arrays alone
            return compared == 0 && needBytes ? ([], $"no byte of chunk {type}:{chunk} was captured, so it cannot be checked")
                : ([new { chunk, type, size = bytes.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)) }], null);
        }
        return ([], $"the chunk cache holds no {type}:{chunk}");
    }
}
